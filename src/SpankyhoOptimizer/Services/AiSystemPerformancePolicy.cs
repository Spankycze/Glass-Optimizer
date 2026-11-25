using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record AiSystemPerformanceSample(DateTime Utc, double CpuPercent, double UsedMemoryMb,
    double SchedulerDelayMs, double FixedWorkMs, string WorkloadKey, double? TemperatureC,
    bool Valid, string Reason, string ActiveComponents = "", double WorkloadCpuPercent = double.NaN);

public sealed record AiPerformanceVerdict(bool Accepted, string Reason, double WorkImprovementPercent);

public static class AiSystemPerformancePolicy
{
    public const int SamplesPerWindow = 6;

    public static bool IsMeasuredCandidate(TweakDefinition tweak) =>
        RustNativeCore.TryAiCandidateQuery(0, tweak?.Id, null, null, out int result) && result == 1;

    // Only the fail-closed wording is managed: without the native core there is
    // no taxonomy to consult, and an empty reason must never look like consent.
    internal const string EvidenceUnavailable = "NativeCore performance evidence unavailable";
    internal const string AccumulatorUnavailable = "NativeCore process accumulator unavailable";

    public static string CandidateDeferredReason(TweakDefinition tweak, string components)
    {
        if (!RustNativeCore.TryAiCandidateQuery(1, tweak?.Id, components, null, out int result))
            return EvidenceUnavailable;
        return RustNativeCore.TryAiReasonText(RustNativeCore.ReasonTableCandidateDeferral, result, out string text)
            ? text : EvidenceUnavailable;
    }

    internal static bool ContainsObservedComponent(string components, string first, string? second = null) =>
        RustNativeCore.TryAiCandidateQuery(2, components, first, second, out int result) && result == 1;

    public static string SampleBlocker(AiSystemPerformanceSample s)
    {
        if (!RustNativeCore.TryAiPerformanceSampleBlocker(s, out int reason))
            return PerformanceReason(-1);
        return reason == 1 ? "Missing/unreliable measurements: " + s.Reason : PerformanceReason(reason);
    }

    public static string WindowBlocker(IReadOnlyList<AiSystemPerformanceSample> window) =>
        PerformanceReason(RustNativeCore.TryAiPerformanceWindowBlocker(window, out int reason) ? reason : -1);

    internal static bool WindowNoiseTooHigh(IReadOnlyList<AiSystemPerformanceSample> window, bool allowNative = true) =>
        !RustNativeCore.TryAiPerformanceWindowNoisy(window, out bool noisy) || noisy;

    private static string PerformanceReason(int reason) =>
        RustNativeCore.TryAiReasonText(RustNativeCore.ReasonTablePerformance, reason, out string text)
            ? text : EvidenceUnavailable;

    public static AiPerformanceVerdict Compare(IReadOnlyList<AiSystemPerformanceSample> baseline,
        IReadOnlyList<AiSystemPerformanceSample> candidate, IReadOnlyList<AiSystemPerformanceSample> reference)
    {
        if (!RustNativeCore.TryAiPerformanceCompare(baseline, candidate, reference, out int reason, out double improvement))
            return new(false, PerformanceReason(-1), 0);
        if (reason != 0)
            return new(false, PerformanceReason(reason), 0);
        return new(true, $"A/B/A fixed-work improvement {improvement:0.0}% with stable workload; memory/scheduler guards passed", improvement);
    }
    internal enum WindowMetric { FixedWork, Cpu, Memory, Foreground, Temperature, Delay }

    internal static double WindowMedian(IReadOnlyList<AiSystemPerformanceSample> window, WindowMetric metric) =>
        RustNativeCore.TryAiPerformanceWindowMedian(window, metric, out double median) ? median : double.NaN;

    public static double Median(IEnumerable<double> values) =>
        RustNativeCore.TryAiPerformanceMedian(values.ToArray(), out double median) ? median : double.NaN;
}

public sealed class AiSystemPerformanceProbe
{
    private static bool ReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        return RustNativeCore.TryReadSystemTimes(out idle, out kernel, out user);
    }

    internal static bool ReadPhysicalMemory(out ulong total, out ulong available)
    {
        return RustNativeCore.TryReadPhysicalMemory(out total, out available);
    }

    private readonly ProcessSamplingHistory _cpuHistory = new();
    private readonly PerformanceProcessAccumulator _processAccumulator = new();
    // Reuse the conservative, PID/name-verified denied-native-CPU policy of
    // adaptive power sampling. Never cache successful reads or skip foreground.
    private readonly AdaptiveCpuAccessDeniedCache _deniedCpuReads = new();
    private ulong _idle, _total;
    private DateTime _at;
    private bool _lastNativeCpuReadable;
    private bool _fixedWorkWarmed;
    private static readonly bool ProbeTimingEnabled =
        Environment.GetCommandLineArgs().Contains("--ai-power-evidence-smoke", StringComparer.Ordinal);
    private readonly SemaphoreSlim _sampleGate = new(1, 1);
    // At most one running and one queued probe; discard stale bursts safely.
    private readonly SemaphoreSlim _pendingSlots = new(2, 2);

    private static bool IsObservedComponent(string name) =>
        RustNativeCore.TryAiCandidateQuery(3, name, null, null, out int result) && result == 1;

    // Process.GetProcesses and per-process CPU reads are synchronous native calls.
    // Keep that work off any WinUI/caller dispatcher, including preflight ticks.
    public async Task<AiSystemPerformanceSample> SampleAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!await _pendingSlots.WaitAsync(0, token).ConfigureAwait(false))
            return new AiSystemPerformanceSample(DateTime.UtcNow, double.NaN, double.NaN,
                double.NaN, double.NaN, string.Empty, null, false,
                "Native process sampler busy; stale queued read skipped");
        try
        {
            // A queued observation expires rather than becoming stale evidence
            // if native sampling stalls. Never interrupt the active native read.
            if (!await _sampleGate.WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false))
                return new AiSystemPerformanceSample(DateTime.UtcNow, double.NaN, double.NaN,
                    double.NaN, double.NaN, string.Empty, null, false,
                    "Native process sampler busy; stale queued read skipped");
            try
            {
                return await Task.Run(() => SampleCoreAsync(token), token).ConfigureAwait(false);
            }
            finally
            {
                _sampleGate.Release();
            }
        }
        finally
        {
            _pendingSlots.Release();
        }
    }

    private async Task<AiSystemPerformanceSample> SampleCoreAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long sampleStart = Stopwatch.GetTimestamp();
        DateTime now = DateTime.UtcNow;
        string reason = "";
        bool nativeCpuReadable = ReadSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        ulong total = kernel + user;
        bool warmed = nativeCpuReadable && AiNativeSamplingValidity.CanCompareCpu(
            _lastNativeCpuReadable, _at, now, _total, total, _idle, idle);
        long elapsedTicks = (now - _at).Ticks;
        double cpu = RustNativeCore.SampleCpu(warmed, idle, _idle, total, _total);
        _idle = idle; _total = total; _at = now;
        _lastNativeCpuReadable = nativeCpuReadable;
        bool nativeMemoryReadable = ReadPhysicalMemory(out ulong totalPhys, out ulong availPhys);
        bool memoryValuesValid = AiNativeSamplingValidity.TryUsedMemoryMb(totalPhys, availPhys, out double usedMb);
        bool valid;
        var foregroundBefore = ForegroundProcessProbe.GetWindowIdentity();
        bool foregroundFound = false;
        string foregroundName = string.Empty;
        double foregroundAppCpu = 0;
        int processorCount = Environment.ProcessorCount;
        var nativeSnapshot = _cpuHistory.BeginSnapshot();
        if (nativeSnapshot is null)
        {
            return new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty,
                null, false, "NativeCore process CPU snapshot unavailable",
                string.Empty, double.NaN);
        }
        _processAccumulator.Reset();
        _deniedCpuReads.BeginCycle(now);
        void ConsumeProcess(RustNativeCore.ProcessCpuSnapshotRow process)
        {
            if (_deniedCpuReads.ShouldSkip(process.Id, process.Name, foregroundBefore.ProcessId))
                return;
            if (!process.CpuReadable)
                return; // Unreadable evidence must remain UNKNOWN, not zero.
            var current = TimeSpan.FromTicks((long)Math.Min(process.CpuTicks, (ulong)long.MaxValue));
            _cpuHistory.Record(process);
            if (_cpuHistory.TryGetPrevious(process, out var before) && current > before)
            {
                double processCpu = RustNativeCore.ProcessCpu((current - before).Ticks, elapsedTicks, processorCount);
                _processAccumulator.Add(process.Id, process.Name, processCpu, IsObservedComponent(process.Name));
                if (foregroundFound &&
                    string.Equals(process.Name, foregroundName, StringComparison.OrdinalIgnoreCase))
                    foregroundAppCpu += processCpu;
            }
        }
        if (foregroundBefore.ProcessId > 0)
        {
            foreach (var process in nativeSnapshot)
            {
                if (process.Id != foregroundBefore.ProcessId) continue;
                foregroundName = process.Name;
                foregroundFound = !string.IsNullOrWhiteSpace(foregroundName);
                break;
            }
        }
        foreach (var process in nativeSnapshot)
        {
            token.ThrowIfCancellationRequested();
            ConsumeProcess(process);
            if (process.Id == foregroundBefore.ProcessId)
            {
                foregroundName = process.Name;
                foregroundFound = !string.IsNullOrWhiteSpace(foregroundName);
            }
        }
        if (!_cpuHistory.Commit())
        {
            return new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty,
                null, false, "NativeCore process CPU history commit unavailable",
                _processAccumulator.GetObservedComponents(), double.NaN);
        }
        var foregroundAfterEnumeration = ForegroundProcessProbe.GetWindowIdentity();
        string observedComponents = _processAccumulator.GetObservedComponents();
        int coverage = RustNativeCore.SampleCoverage(warmed, nativeCpuReadable, nativeMemoryReadable,
            memoryValuesValid, _processAccumulator.IsValid, cpu, _processAccumulator.TotalCpu);
        valid = coverage == 0;
        reason = RustNativeCore.TryAiReasonText(RustNativeCore.ReasonTableCoverage, coverage, out string coverageReason)
            ? coverageReason : AiSystemPerformancePolicy.AccumulatorUnavailable;
        // Invalid native evidence can never enter an A/B/A window. Avoid the
        // extra scheduler delay and synthetic CPU workload on these samples;
        // retain process-history commit above for the next valid reading.
        if (!valid)
            return new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty,
                null, false, reason, observedComponents, double.NaN);
        double enumerationMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
        long scheduleStart = Stopwatch.GetTimestamp();
        await Task.Delay(20, token).ConfigureAwait(false);
        double scheduledMs = Stopwatch.GetElapsedTime(scheduleStart).TotalMilliseconds;
        double delay = Math.Max(0, scheduledMs - 20);
        token.ThrowIfCancellationRequested();
        long workStart = Stopwatch.GetTimestamp();
        RustNativeCore.RunFixedWork();
        double workMs = Stopwatch.GetElapsedTime(workStart).TotalMilliseconds;
        // Exclude first-call interop and instruction-cache warm-up from A/B/A evidence.
        if (!_fixedWorkWarmed)
        {
            _fixedWorkWarmed = true;
            valid = false;
            reason = "Fixed-work measurement requires warm-up";
        }
        if (ProbeTimingEnabled)
            LogService.Info("power", $"AI_PROBE_PHASE_TIMING enumerationMs={enumerationMs:0.000} " +
                $"scheduleMs={scheduledMs:0.000} fixedWorkMs={workMs:0.000}");
        // A foreground switch while the 20ms scheduler/fixed-work probe
        // executes invalidates the sample, including same-PID HWND changes.
        var foregroundAfterProbe = ForegroundProcessProbe.GetWindowIdentity();
        bool foregroundComparable = AiEppForegroundEvidencePolicy.IsComparable(
            foregroundBefore, foregroundAfterEnumeration, foregroundFound,
            foregroundName, foregroundAppCpu) &&
            AiEppForegroundEvidencePolicy.IsComparable(
                foregroundBefore, foregroundAfterProbe, foregroundFound,
                foregroundName, foregroundAppCpu);
        if (!foregroundComparable)
        {
            valid = false;
            reason = "Foreground process/window or CPU evidence changed";
        }
        string key = foregroundComparable
            ? AiEppForegroundEvidencePolicy.WorkloadKey(foregroundBefore, foregroundName)
            : string.Empty;
        var telemetry = AdaptivePowerRuntimeService.ReadStatus();
        double? temperature = null;
        if (telemetry is not null && RustNativeCore.TrySampleFreshTemperature(now.Ticks,
                telemetry.UpdatedUtc.Ticks, telemetry.TemperatureC.HasValue,
                telemetry.TemperatureC ?? double.NaN, out double freshTemperature))
            temperature = freshTemperature;
        return new(now, cpu, usedMb, delay, workMs, key, temperature, valid, reason,
            observedComponents, foregroundComparable ? foregroundAppCpu : double.NaN);
    }
}
