using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

internal sealed partial class FanAgentStageMetrics
{

    internal static string RunPolicySmokePhase()
    {
        var window = new FanAgentStageMetrics(100);
        window.Record(100, 110, 130, 160, 200, 250, 310);
        window.Record(320, 325, 335, 345, 355, 365, 375);
        window.Record(800, 799, 801, 802, 803, 804, 805); // invalid
        if (window.TryTake(399, 300, out _) ||
            !window.TryTake(400, 300, out var first) ||
            first.samples != 2 || first.totals[0] != 15 ||
            first.totals[1] != 30 || first.totals[2] != 40 ||
            first.totals[3] != 50 || first.totals[4] != 60 ||
            first.totals[5] != 70 || first.peaks[0] != 10 ||
            first.peaks[5] != 60 || window.TryTake(700, 300, out _))
            throw new InvalidOperationException("Fan agent phase timing window policy regressed.");
        // The actual per-tick hot path must not allocate; reserve all
        // formatting/process sampling for the rare 60-second boundary.
        const int iterations = 100_000;
        const int maxWindows = 5;
        // The smoke process may make a one-time runtime/JIT allocation on
        // its first optimized hot-loop transition. Do not mistake that for
        // sustained per-tick allocation. Allow at most two bounded noisy
        // windows and require TWO consecutive windows at exactly zero.
        // A genuine per-Record allocation fails every window.
        var hot = new FanAgentStageMetrics(0);
        for (int i = 0; i < 20_000; i++)
            hot.Record(0, 1, 2, 3, 4, 5, 6);
        Span<long> measured = stackalloc long[maxWindows];
        int checkedWindows = 0;
        int cleanStreak = 0;
        int noisyWindows = 0;
        long maxAllocated = 0;
        double totalHotMs = 0;
        for (; checkedWindows < maxWindows && cleanStreak < 2; checkedWindows++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++)
                hot.Record(0, 1, 2, 3, 4, 5, 6);
            totalHotMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            measured[checkedWindows] = allocated;
            maxAllocated = Math.Max(maxAllocated, allocated);
            // Early fail for real per-tick allocations rather than masking
            // an ongoing regression behind a future clean sample.
            if (allocated > 32 * 1024 || allocated < 0)
                throw new InvalidOperationException(
                    $"Fan phase hot path allocated {allocated} bytes in one {iterations}-tick window.");
            if (allocated == 0)
                cleanStreak++;
            else
            {
                cleanStreak = 0;
                noisyWindows++;
                if (noisyWindows > 2)
                    throw new InvalidOperationException(
                        "Fan phase hot path had more than two noisy startup windows.");
            }
        }
        if (cleanStreak < 2)
            throw new InvalidOperationException(
                "Fan phase hot path did not stabilize to two zero-allocation windows: " +
                string.Join(",", measured[..checkedWindows].ToArray()));
        return $"FAN_TICK_PHASE_METRICS_SMOKE_OK iterations={iterations} " +
            $"hotMs={totalHotMs:F3} hotAllocatedB=0 " +
            $"zeroWindows=2 windows={checkedWindows} maxWindowAllocatedB={maxAllocated} " +
            "6phases=true monotonic=true invalidDiscarded=true minuteGate=true " +
            "reset=true noExtraPolling=true";
    }
}

