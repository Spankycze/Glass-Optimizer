using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Automatically gathers bounded, READ-ONLY Windows scheduling evidence when the
/// FanAgent already observes relevant CPU pressure. It never changes CPU Sets,
/// affinity, timer resolution, process priorities, RAM, or OS settings.
/// The autonomous priority engine can defer a NEW trial when severe wake jitter
/// was confirmed. No resident thread, polling service or new process.
/// </summary>
internal static partial class AiSchedulerAutoEvidenceService
{
    internal readonly record struct Evidence(
        DateTime CapturedUtc, int CpuSetCount, int ProcessorGroups,
        int EfficiencyClasses, double WakeJitterP95Ms, int WakeSamples,
        bool HighResolutionTimerAvailable);

    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMinutes(15);
    // Maximum two early retries, then full 15-minute cadence on persistent failure.
    private static readonly TimeSpan FailedProbeRetryInterval = TimeSpan.FromMinutes(1);
    private const int MaximumQuickRetries = 2;
    private static readonly TimeSpan EvidenceLifetime = TimeSpan.FromMinutes(20);
    private const int WakeSampleCount = 16;
    private const double RequestedWakeMs = 5;
    private const double SevereWakeJitterMs = 20;
    private const double WakeProbeBudgetMs = 250;
    private const double MaxQueuedProbeDelaySeconds = 2;

    private static long _lastProbeTimestamp;
    private static int _running;
    private static Evidence _last;
    private static readonly object EvidenceLock = new();
    private static bool _admissionOpen;
    private static int _admissionGeneration;
    private static int _consecutiveIncompleteProbes;

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        [Out] byte[]? information, uint bufferLength, out uint returnedLength,
        nint process, uint flags);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWaitableTimerEx(
        nint securityAttributes, string? name, uint flags, uint desiredAccess);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(
        nint timer, ref long dueTime, int period, nint completionRoutine,
        nint completionArg, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    internal static bool IsEligible(bool enabled, double cpuLoad, bool gameActive)
    {
        if (RustNativeCore.TrySchedulerEvidenceEligible(enabled, cpuLoad, gameActive, out bool eligible))
            return eligible;
        return enabled && !gameActive && double.IsFinite(cpuLoad) &&
            cpuLoad is >= 25 and <= 100;
    }

    // A queued ThreadPool work item is not a licence to probe minutes later,
    // when the workload may have changed. Clock remains monotonic.
    internal static bool IsFreshQueuedProbe(
        long queuedAt, long startedAt, long frequency)
    {
        if (RustNativeCore.TrySchedulerEvidenceFreshQueuedProbe(
                queuedAt, startedAt, frequency, out bool fresh))
            return fresh;
        return queuedAt > 0 && startedAt >= queuedAt && frequency > 0 &&
            (double)(startedAt - queuedAt) / frequency <= MaxQueuedProbeDelaySeconds;
    }

    internal static bool ShouldProbe(
        double cpuLoad, bool gameActive, long lastTimestamp, long currentTimestamp,
        long frequency, int consecutiveIncompleteProbes = 0)
    {
        if (RustNativeCore.TrySchedulerEvidenceShouldProbe(
                cpuLoad, gameActive, lastTimestamp, currentTimestamp, frequency,
                consecutiveIncompleteProbes, out bool shouldProbe))
            return shouldProbe;
        if (!IsEligible(true, cpuLoad, gameActive) ||
            currentTimestamp <= 0 || frequency <= 0)
            return false;
        if (lastTimestamp <= 0 || currentTimestamp < lastTimestamp)
            return true;
        // Retry unavailable/partial native evidence promptly, without creating
        // an unbounded polling loop when Windows does not support the API.
        TimeSpan cadence = consecutiveIncompleteProbes is > 0 and <= MaximumQuickRetries
            ? FailedProbeRetryInterval : ProbeInterval;
        return (double)(currentTimestamp - lastTimestamp) / frequency >=
            cadence.TotalSeconds;
    }

    internal static bool SevereJitter(Evidence evidence, DateTime nowUtc)
    {
        if (RustNativeCore.TrySchedulerEvidenceSevereJitter(
                evidence.CapturedUtc, nowUtc, evidence.CpuSetCount, evidence.ProcessorGroups,
                evidence.EfficiencyClasses, evidence.WakeJitterP95Ms, evidence.WakeSamples,
                evidence.HighResolutionTimerAvailable, out bool severe))
            return severe;
        return evidence.CapturedUtc != default &&
            nowUtc >= evidence.CapturedUtc &&
            nowUtc - evidence.CapturedUtc <= EvidenceLifetime &&
            HasCompleteNativeEvidence(evidence) &&
            evidence.WakeJitterP95Ms >= SevereWakeJitterMs;
    }

    // Any failed/partial probe must not publish stale or misleading evidence.
    // Unsupported native APIs also count as incomplete and are rate-limited.
    internal static bool HasCompleteNativeEvidence(Evidence evidence)
    {
        if (RustNativeCore.TrySchedulerEvidenceHasCompleteNativeEvidence(
                evidence.CapturedUtc, evidence.CpuSetCount, evidence.ProcessorGroups,
                evidence.EfficiencyClasses, evidence.WakeJitterP95Ms, evidence.WakeSamples,
                evidence.HighResolutionTimerAvailable, out bool complete))
            return complete;
        return evidence.CapturedUtc != default && evidence.CpuSetCount > 0 &&
            evidence.ProcessorGroups > 0 && evidence.EfficiencyClasses > 0 &&
            evidence.HighResolutionTimerAvailable && evidence.WakeSamples == WakeSampleCount &&
            double.IsFinite(evidence.WakeJitterP95Ms) && evidence.WakeJitterP95Ms >= 0;
    }

    // B and A2 already under way always retain their original journal/rollback
    // path. Only a NEW B-phase candidate may be deferred by severe jitter.
    internal static bool ShouldDeferNewPriorityTrial(
        bool ownedOrRestoredReference, Evidence evidence, DateTime nowUtc)
    {
        if (RustNativeCore.TrySchedulerEvidenceShouldDeferNewPriorityTrial(
                ownedOrRestoredReference, evidence.CapturedUtc, nowUtc, evidence.CpuSetCount,
                evidence.ProcessorGroups, evidence.EfficiencyClasses, evidence.WakeJitterP95Ms,
                evidence.WakeSamples, evidence.HighResolutionTimerAvailable, out bool shouldDefer))
            return shouldDefer;
        return !ownedOrRestoredReference && SevereJitter(evidence, nowUtc);
    }

    // Fail open on unknown evidence, unsupported APIs, or a clock anomaly.

    internal static Evidence Latest
    {
        get
        {
            lock (EvidenceLock) return _last;
        }
    }

    // Generation changes on every admission transition. A queued probe
    // never borrows permission from a later game/AI/CPU workload.
    private static bool IsCurrentAdmission(int generation)
    {
        lock (EvidenceLock)
            return _admissionOpen && generation == _admissionGeneration;
    }


}
