using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunOverviewHistoryLookupBenchmarkPhase()
    {
        DateTime first = new(2026, 10, 12, 10, 0, 0, DateTimeKind.Utc);
        const int points = 1950;
        const int iterations = 4800;
        var history = new System.Collections.Generic.List<OverviewPerfSample>(points);
        for (int i = 0; i < points; i++)
            history.Add(new OverviewPerfSample(first.AddSeconds(i * 2), i % 100, null, 42, 0));
        static int Linear(System.Collections.Generic.IReadOnlyList<OverviewPerfSample> list, DateTime cutoff)
        {
            int i = 0;
            while (i < list.Count && list[i].Utc < cutoff) i++;
            return i;
        }

        if (FindFirstOverviewSampleAtOrAfter(Array.Empty<OverviewPerfSample>(), first) != 0)
            throw new InvalidOperationException("Overview empty history lower-bound regression.");
        for (int i = -3; i < points + 3; i++)
        {
            DateTime cutoff = first.AddSeconds(i * 2);
            if (Linear(history, cutoff) != FindFirstOverviewSampleAtOrAfter(history, cutoff))
                throw new InvalidOperationException("Overview time cutoff does not match prior linear scan.");
        }
        for (int i = 0; i < 15; i++)
        {
            var cutoff = first.AddSeconds((i * 251) % 4100);
            _ = Linear(history, cutoff);
            _ = FindFirstOverviewSampleAtOrAfter(history, cutoff);
        }
        DateTime latest = history[^1].Utc;
        int checksumOld = 0, checksumNew = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            int range = i % 4 switch { 0 => 1, 1 => 5, 2 => 15, _ => 60 };
            checksumOld += Linear(history, latest.AddMinutes(-range));
        }
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            int range = i % 4 switch { 0 => 1, 1 => 5, 2 => 15, _ => 60 };
            checksumNew += FindFirstOverviewSampleAtOrAfter(history, latest.AddMinutes(-range));
        }
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (checksumOld != checksumNew || oldBytes > 1024 || newBytes > 1024)
            throw new InvalidOperationException("Overview binary cutoff work or allocations regressed.");
        return $"OVERVIEW_HISTORY_CUTOFF_BENCH_OK points={points} queries={iterations} " +
            $"linearMs={oldMs:F3} binaryMs={newMs:F3} " +
            $"linearAllocB={oldBytes} binaryAllocB={newBytes} sameResults=true";
    }
}

