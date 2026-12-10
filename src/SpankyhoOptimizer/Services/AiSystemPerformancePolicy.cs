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
        RustNativeCore.TryAiCandidateQuery(0, tweak?.Id, null, out int result) && result == 1;

    // Only the fail-closed wording is managed: without the native core there is
    // no taxonomy to consult, and an empty reason must never look like consent.
    internal const string EvidenceUnavailable = "NativeCore performance evidence unavailable";
    internal const string AccumulatorUnavailable = "NativeCore process accumulator unavailable";

    public static string CandidateDeferredReason(TweakDefinition tweak, string components)
    {
        if (!RustNativeCore.TryAiCandidateQuery(1, tweak?.Id, components, out int result))
            return EvidenceUnavailable;
        return RustNativeCore.TryAiReasonText(RustNativeCore.ReasonTableCandidateDeferral, result, out string text)
            ? text : EvidenceUnavailable;
    }

    public static string SampleBlocker(AiSystemPerformanceSample s)
    {
        if (!RustNativeCore.TryAiPerformanceSampleBlocker(s, out int reason))
            return PerformanceReason(-1);
        return reason == 1 ? "Missing/unreliable measurements: " + s.Reason : PerformanceReason(reason);
    }

    public static string WindowBlocker(IReadOnlyList<AiSystemPerformanceSample> window) =>
        PerformanceReason(RustNativeCore.TryAiPerformanceWindowBlocker(window, out int reason) ? reason : -1);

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

public sealed partial class AiSystemPerformanceProbe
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
        RustNativeCore.TryAiCandidateQuery(3, name, null, out int result) && result == 1;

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
        var (earlyHandled, earlySample, now, cpu, usedMb, elapsedTicks, foregroundBefore, foregroundFound, foregroundName, foregroundAppCpu, processorCount, nativeSnapshot, warmed, nativeCpuReadable, nativeMemoryReadable, memoryValuesValid) = await SampleCoreSetupPhaseAsync(token);
        if (earlyHandled) return earlySample!;
        var (enumHandled, enumSample, valid, reason, observedComponents, foregroundAfterEnumeration, foregroundAppCpu2, foregroundFound2, foregroundName2) = SampleCoreEnumPhase(token, now, cpu, usedMb, elapsedTicks, foregroundBefore, foregroundFound, foregroundName, foregroundAppCpu, processorCount, nativeSnapshot, warmed, nativeCpuReadable, nativeMemoryReadable, memoryValuesValid);
        if (enumHandled) return enumSample!;
        return await SampleCoreProbePhaseAsync(token, now, cpu, usedMb, foregroundBefore, foregroundAfterEnumeration, foregroundFound2, foregroundName2, foregroundAppCpu2, observedComponents, valid, reason);
    }
}
