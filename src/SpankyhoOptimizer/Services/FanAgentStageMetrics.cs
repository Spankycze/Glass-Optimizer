using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Monotonic, allocation-free per-tick phase accounting on the existing fan
/// worker. No new thread, timer, native scan or change to the cooling cadence.
/// All diagnostics, including logging, are best effort and never govern fans.
/// </summary>
internal sealed partial class FanAgentStageMetrics
{
    private static readonly string[] PhaseNames =
        { "profile", "telemetry", "hid", "ai", "fanPower", "status" };
    private readonly long[] _totals = new long[6];
    private readonly long[] _peaks = new long[6];
    private long _windowStart;
    private int _samples;
    private double _previousCpuMs = -1;

    internal FanAgentStageMetrics(long? initialTimestamp = null) =>
        _windowStart = initialTimestamp ?? Stopwatch.GetTimestamp();

    internal void Record(long t0, long t1, long t2, long t3,
        long t4, long t5, long t6)
    {
        if (t0 < 0 || t1 < t0 || t2 < t1 || t3 < t2 ||
            t4 < t3 || t5 < t4 || t6 < t5)
            return;
        long a = t1 - t0, b = t2 - t1, c = t3 - t2;
        long e = t4 - t3, f = t5 - t4, g = t6 - t5;
        Add(0, a); Add(1, b); Add(2, c);
        Add(3, e); Add(4, f); Add(5, g);
        _samples++;
    }

    private void Add(int index, long ticks)
    {
        _totals[index] += ticks;
        if (ticks > _peaks[index]) _peaks[index] = ticks;
    }

    // The only allocations occur at the once-per-minute diagnostic boundary.
    internal bool TryTake(long nowTicks, long windowTicks,
        out (int samples, long[] totals, long[] peaks) snapshot)
    {
        snapshot = default;
        if (_samples <= 0 || nowTicks < _windowStart ||
            nowTicks - _windowStart < windowTicks)
            return false;
        snapshot = (_samples, (long[])_totals.Clone(), (long[])_peaks.Clone());
        Array.Clear(_totals);
        Array.Clear(_peaks);
        _samples = 0;
        _windowStart = nowTicks;
        return true;
    }

    internal void ReportIfDue()
    {
        try
        {
            long now = Stopwatch.GetTimestamp();
            if (!TryTake(now, Stopwatch.Frequency * 60L, out var snapshot))
                return;
            double scale = 1000d / Stopwatch.Frequency;
            var phases = new System.Text.StringBuilder(256);
            for (int i = 0; i < PhaseNames.Length; i++)
            {
                if (i != 0) phases.Append(' ');
                phases.Append(PhaseNames[i]).Append("AvgMs=")
                    .Append((snapshot.totals[i] * scale / snapshot.samples).ToString("F2",
                        System.Globalization.CultureInfo.InvariantCulture))
                    .Append("MaxMs=")
                    .Append((snapshot.peaks[i] * scale).ToString("F2",
                        System.Globalization.CultureInfo.InvariantCulture));
            }
            if (!RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpu) ||
                !RustNativeCore.TryReadCurrentProcessWorkingSet(out long nativeWorkingSet) ||
                !RustNativeCore.TryReadCurrentProcessHandleCount(out int handles))
                return;
            double totalCpuMs = nativeCpu.TotalMilliseconds;
            double cpuDeltaMs = _previousCpuMs < 0 ? -1 :
                Math.Max(0, totalCpuMs - _previousCpuMs);
            _previousCpuMs = totalCpuMs;
            double workingSetMiB = nativeWorkingSet / 1048576d;
            LogService.Info("lianli",
                $"FAN_TICK_PHASES samples={snapshot.samples} cpuDeltaMs={cpuDeltaMs:F1} " +
                $"workingSetMiB={workingSetMiB:F2} " +
                $"privateMiB=NA handles={handles} threads=NA {phases}");
        }
        catch
        {
            // Never allow optional metrics to interrupt the cooling worker.
        }
    }

    internal static string RunPolicySmoke()
    {
        return RunPolicySmokePhase();
    }
}
