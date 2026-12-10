using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AdaptiveProcessSampleMetricWindow : IDisposable
{

    private static string RunFunctionalSmokePhase3(bool useNative, AdaptiveProcessSampleMetricWindow stats)
    {
        stats.Add(double.NaN, 1, 1, 1, 1, 1, 1, 1, false);
        stats.Add(1, -1, 1, 1, 1, 1, 1, 1, false);
        if (stats.Count != 0)
            throw new InvalidOperationException("Invalid sampling metric accepted.");
        const int rounds = 32768;
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
            stats.Add(2.5, 50, 180, 360, 45, 135, 1, 4, (i & 3) == 0,
                0, 140, 35, 90);
        var hot = stats.TakeAndReset();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (hot.Scans != rounds || hot.WorkingSetRefreshes != rounds / 4 ||
            hot.NativeWorkingSetReads != rounds || hot.WorkingSetCacheHits != rounds * 4 ||
            hot.MaxMs != 2.5 || hot.MeanMs != 2.5 ||
            hot.MeanThreads != 360 || hot.MaxThreads != 360 ||
            hot.DuplicateCandidatesSkipped != 0 ||
            hot.NativeCpuReadAttempts != rounds * 140 ||
            hot.CpuAccessDenied != rounds * 35 ||
            hot.SuppressedDeniedCpuReads != rounds * 90 ||
            bytes > 128)
            throw new InvalidOperationException(
                "Adaptive process sampling telemetry allocated or double-counted.");
        return $"ADAPTIVE_PROCESS_METRIC_WINDOW_SMOKE_OK mode={(useNative ? "native" : "managed")} " +
            $"activeNative={stats.IsNative} scans={rounds} elapsedMs={elapsedMs:0.###} " +
            $"allocBytes={bytes} perMinuteAggregates=true cpuDeniedAttempts=true " +
            "cpuDeniedSkipped=true correctMinMeanMax=true writes=0";
    }
}
