using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Bounded WM_NULL response-time PROXY. It is not input-to-photon latency,
/// frame time, scheduling fairness or proof that Windows became faster.
/// Readings are only comparable for the same foreground PID and HWND.
/// </summary>
internal static partial class AiForegroundWindowResponsePolicy
{
    internal const int NativeTimeoutMs = 80;
    internal const int RequiredSamples = 2;
    internal static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(65);

    internal sealed record Snapshot(
        DateTime ObservedUtc, int ForegroundPid, long WindowHandle,
        double? RoundTripMs, string Reason);

    internal readonly record struct Window(
        int Count, double TotalMs, double MinimumMs, double MaximumMs,
        DateTime LastUpdatedUtc, long WindowHandle)
    {
        internal double AverageMs => Count > 0 ? TotalMs / Count : double.NaN;
    }

    internal static bool CanProbe(
        bool aiEnabled, AdaptivePowerRuntimeStatus? power,
        AiWorkloadClass workload, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseCanProbe(aiEnabled, power, workload, nowUtc);

    internal static bool FreshValid(
        Snapshot? sample, int expectedPid, DateTime phaseSinceUtc, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseSample(0, sample, expectedPid, 0, phaseSinceUtc, nowUtc);

    internal static bool NativeProbeFailedDuringTrial(
        Snapshot? sample, int expectedPid, DateTime phaseSinceUtc, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseSample(1, sample, expectedPid, 0, phaseSinceUtc, nowUtc);

    internal static bool WindowSwitched(
        Snapshot? sample, int expectedPid, long expectedWindowHandle,
        DateTime phaseSinceUtc, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseSample(2, sample, expectedPid, expectedWindowHandle, phaseSinceUtc, nowUtc);

    internal static bool StableWindow(Window readings) =>
        RustNativeCore.ForegroundResponseWindows(0, readings, default, default);

    internal static bool IsCurrentDisplaySample(
        Snapshot? sample, int currentForegroundPid, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseSample(3, sample, currentForegroundPid, 0, DateTime.MinValue, nowUtc);

    internal static Window AddDistinct(
        Window current, Snapshot? sample,
        int expectedPid, DateTime phaseSinceUtc, DateTime nowUtc) =>
        RustNativeCore.ForegroundResponseAdd(current, sample, expectedPid, phaseSinceUtc, nowUtc);

    internal static bool SignificantRegression(Window baseline, Window candidate) =>
        RustNativeCore.ForegroundResponseWindows(1, baseline, candidate, default);

    internal static bool ComparableAba(
        Window baseline, Window candidate, Window restored) =>
        RustNativeCore.ForegroundResponseWindows(2, baseline, candidate, restored);

    internal static string Describe(Window baseline, Window candidate, Window restored)
    {
        if (!ComparableAba(baseline, candidate, restored))
            return "WM_NULL odezva okna: nesrovnatelné vzorky, bez výkonového závěru";
        return $"WM_NULL odezva okna (indikátor, ne input lag): " +
            $"A={baseline.AverageMs:0.##} ms / B={candidate.AverageMs:0.##} ms / " +
            $"A={restored.AverageMs:0.##} ms; nezaručuje vyšší FPS ani rychlejší Windows";
    }

    internal static string RunFunctionalSmoke()
    {
        var (now, power, first, second, baseline, duplicated, trial, restored, noisyBaseline) = RunForegroundPolicyFixturesPhase();
        RunForegroundPolicyAssertionsPhase(now, power, first, second, baseline, duplicated, trial, restored, noisyBaseline);
        const int count = 32768;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long tickStart = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
            if (!FreshValid(second, 501, now.AddMinutes(-2), now))
                throw new InvalidOperationException("Unexpected loss of valid GUI probe.");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(tickStart).TotalMilliseconds;
        if (bytes > 128)
            throw new InvalidOperationException("Foreground response policy hot path allocated memory.");
        return $"AI_FOREGROUND_RESPONSE_POLICY_SMOKE_OK gameExcluded=true " +
            $"windowPidBound=true windowSwitchRollback=true stableAba=true " +
            $"restoredResponseMustMatchOriginal=true " +
            $"displayBoundToCurrentPid=true timedOutIgnored=true noFakeFpsGain=true " +
            $"syntheticChecks={count} elapsedMs={ms:0.###} allocBytes={bytes} writes=0";
    }
}
