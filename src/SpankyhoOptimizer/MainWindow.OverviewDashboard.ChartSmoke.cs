using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal static string RunOverviewRamValiditySmoke()
    {
        const ulong gib = 1024UL * 1024 * 1024;
        var normal = ComputeOverviewRamSnapshot(8 * gib, 3 * gib, 63);
        var empty = ComputeOverviewRamSnapshot(8 * gib, 8 * gib, 0);
        var full = ComputeOverviewRamSnapshot(8 * gib, 0, 100);
        var failed = ComputeOverviewRamSnapshot(0, 0, 0);
        var invalidAvailable = ComputeOverviewRamSnapshot(8 * gib, 9 * gib, 50);
        var invalidLoad = ComputeOverviewRamSnapshot(8 * gib, 4 * gib, 101);
        var huge = ComputeOverviewRamSnapshot(ulong.MaxValue, ulong.MaxValue, 0);
        if (normal.Percent != 63 || normal.UsedGb != 5 ||
            normal.TotalGb != 8 ||
            empty.Percent != 0 || empty.UsedGb != 0 ||
            full.Percent != 100 || full.UsedGb != 8 ||
            failed.Percent != null || invalidAvailable.Percent != null ||
            invalidLoad.Percent != null || huge.Percent != 0 ||
            !double.IsFinite(huge.TotalGb) ||
            !FormatOverviewRamSummary(failed).Contains("nedostupn", StringComparison.Ordinal) ||
            !FormatOverviewRamSummary(normal).Contains("63%", StringComparison.Ordinal))
            throw new InvalidOperationException("RAM native snapshot validity/summary regression.");

        var ramPoints = new PointCollection();
        if (AppendOverviewOptionalMetricPoint(ramPoints, failed.Percent, 38) ||
            !AppendOverviewOptionalMetricPoint(ramPoints, empty.Percent, 138) ||
            !AppendOverviewOptionalMetricPoint(ramPoints, normal.Percent, 238) ||
            ramPoints.Count != 2 ||
            Math.Abs(ramPoints[0].Y - 78) > 0.001 ||
            Math.Abs(ramPoints[1].Y - 35.16) > 0.001)
            throw new InvalidOperationException("RAM missing/true-zero history graph regression.");
        return "OVERVIEW_RAM_VALIDITY_OK cases=12 unavailableNotZero=true " +
            "nativeValidation=true trueZero=true full=true hugeSafe=true " +
            "summaryExplicit=true chartRecovered=true writes=0";
    }

    // History is chronological (clock rollback resets it on ingestion).
    // The 60-minute chart keeps ~1,800 samples: lower-bound is ~11 timestamp
    // comparisons rather than scanning most of the list every 4 seconds.
    private static int FindFirstOverviewSampleAtOrAfter(
        System.Collections.Generic.IReadOnlyList<OverviewPerfSample> samples, DateTime cutoff)
    {
        int lo = 0, hi = samples.Count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (samples[mid].Utc < cutoff) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // Historical X coordinates are anchored to NOW, not just the latest
    // telemetry sample. If readings pause or a range is reselected, shift
    // the geometry after one horizontal pixel of elapsed window time.
    // This avoids stale screen coordinates without 4-second redraw churn at 60m.
    private static bool IsOverviewChartRenderRedundant(
        DateTime latestUtc, int rangeMinutes, int first, int count,
        DateTime rightEdgeUtc, DateTime renderedUtc, int renderedRange,
        int renderedFirst, int renderedCount, DateTime renderedRightEdgeUtc)
    {
        if (latestUtc != renderedUtc || rangeMinutes != renderedRange ||
            first != renderedFirst || count != renderedCount ||
            renderedRightEdgeUtc == default || rightEdgeUtc < renderedRightEdgeUtc)
            return false;
        long onePixelTicks = Math.Max(1, TimeSpan.FromMinutes(rangeMinutes).Ticks / 474);
        return rightEdgeUtc.Ticks - renderedRightEdgeUtc.Ticks < onePixelTicks;
    }

    internal static string RunOverviewHistoryLookupBenchmark()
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

    internal static string RunOverviewChartRenderPolicySmoke()
    {
        DateTime time = new(2026, 10, 9, 4, 0, 0, DateTimeKind.Utc);
        bool Skip(DateTime latest, int range, int first, int count,
            DateTime rightEdge, DateTime lastRenderTime = default,
            DateTime lastRightEdge = default) =>
            IsOverviewChartRenderRedundant(latest, range, first, count, rightEdge,
                lastRenderTime == default ? time : lastRenderTime, 5, 1, 48,
                lastRightEdge == default ? time : lastRightEdge);

        TimeSpan pixel5m = TimeSpan.FromTicks(TimeSpan.FromMinutes(5).Ticks / 474);
        TimeSpan pixel60m = TimeSpan.FromTicks(TimeSpan.FromMinutes(60).Ticks / 474);
        if (!Skip(time, 5, 1, 48, time) ||
            !Skip(time, 5, 1, 48, time.AddTicks(pixel5m.Ticks - 1)) ||
            Skip(time, 5, 1, 48, time.AddTicks(pixel5m.Ticks)) ||
            Skip(time, 5, 1, 48, time.AddSeconds(-2)) ||
            Skip(time.AddSeconds(2), 5, 1, 48, time) ||
            Skip(time, 15, 1, 48, time) ||
            Skip(time, 5, 2, 48, time) ||
            Skip(time, 5, 1, 47, time))
            throw new InvalidOperationException("Overview chart ignored a changed window, sample or time axis.");
        // 60m is intentionally coarser: old geometry is reused until one
        // 474-column pixel has passed without any new sensor readings.
        if (!IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time.AddTicks(pixel60m.Ticks - 1), time, 60, 1, 48, time) ||
            IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time.AddTicks(pixel60m.Ticks), time, 60, 1, 48, time) ||
            IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time, time, 60, 1, 48, default))
            throw new InvalidOperationException("Overview 60m horizontal-pixel refresh policy regressed.");

        // Native WinUI regression: same sensor readings must move to the left
        // when the displayed 5-minute clock window moves, preserving height.
        var history = new System.Collections.Generic.List<OverviewPerfSample>
        {
            new(time.AddSeconds(-60), 32, 10, 40, 12),
            new(time.AddSeconds(-58), 100, 15, 50, 14)
        };
        var probeCharts = new OverviewSegmentedChart[]
        {
            new(new SolidColorBrush(Microsoft.UI.Colors.Blue)),
            new(new SolidColorBrush(Microsoft.UI.Colors.Blue)),
            new(new SolidColorBrush(Microsoft.UI.Colors.Blue)),
            new(new SolidColorBrush(Microsoft.UI.Colors.Blue)),
            new(null, new SolidColorBrush(Microsoft.UI.Colors.Blue))
        };
        var cursors = new OverviewEnvelopeCursor[]
        {
            new(), new(), new(), new()
        };
        void RenderClockProbe(DateTime now) =>
            RenderOverviewHistoryBatch(history, 0, now.AddMinutes(-5), now,
                cursors, probeCharts[0], probeCharts[1], probeCharts[2],
                probeCharts[3], probeCharts[4]);
        RenderClockProbe(time);
        if (probeCharts[0].SegmentCount != 1 ||
            probeCharts[2].SegmentCount != 1 ||
            probeCharts[4].SegmentCount != 1)
            throw new InvalidOperationException("Chart clock regression broke contiguous sensor runs.");
        var original = probeCharts[0].GetSegment(0)!;
        double originalX = original.StartPoint.X;
        double originalY = original.StartPoint.Y;
        RenderClockProbe(time.AddSeconds(8));
        var shifted = probeCharts[0].GetSegment(0)!;
        double deltaX = originalX - shifted.StartPoint.X;
        if (probeCharts[0].SegmentCount != 1 ||
            Math.Abs(deltaX - 474d * 8 / 300) > .001 ||
            shifted.StartPoint.Y != originalY ||
            probeCharts[4].SegmentCount != 1)
            throw new InvalidOperationException("Historical native geometry froze on unchanged sensor readings.");

        // Pure hotpath probe. Per-call predicate overhead is timed and
        // allocated bytes measured independently of WinUI native rendering.
        const int samples = 32768;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        int redraws = 0;
        for (int i = 0; i < samples; i++)
            if (!IsOverviewChartRenderRedundant(time, 60, 1, 48,
                    time.AddSeconds(i % 12), time, 60, 1, 48, time))
                redraws++;
        double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (redraws <= 0 || redraws >= samples || allocated != 0)
            throw new InvalidOperationException("Overview clock-shift predicate introduced allocation or skipped all redraws.");
        return $"OVERVIEW_CHART_RENDER_POLICY_SMOKE_OK samples={samples} elapsedMs={elapsedMs:F3} allocatedB={allocated} " +
            "duplicate=skipped rolling=redraw range=redraw expired=redraw 5mPixel=true 60mPixel=true nativePathShift=true clockRollback=true";
    }
    private static bool SetOverviewChartPoint(PointCollection points, int index, Windows.Foundation.Point next)
    {
        if (index >= points.Count)
        {
            points.Add(next);
            return true;
        }

        Windows.Foundation.Point current = points[index];
        if (current.X == next.X && current.Y == next.Y)
            return false;

        points[index] = next;
        return true;
    }

    private static void TrimOverviewChartPoints(PointCollection points, int count)
    {
        while (points.Count > count)
            points.RemoveAt(points.Count - 1);
    }

    internal static string RunOverviewChartPointReuseSmoke()
    {
        var points = new PointCollection();
        var first = new Windows.Foundation.Point(38, 78);
        var last = new Windows.Foundation.Point(512, 65);
        if (!SetOverviewChartPoint(points, 0, first) || !SetOverviewChartPoint(points, 1, last))
            throw new InvalidOperationException("Overview chart new points were not added.");
        if (SetOverviewChartPoint(points, 0, first) || SetOverviewChartPoint(points, 1, last))
            throw new InvalidOperationException("Overview chart unchanged points caused redundant WinUI writes.");
        if (points.Count != 2 || points[0].X != 38 || points[1].X != 512 || points[1].Y != 65)
            throw new InvalidOperationException("Overview chart steady-state points were not retained.");

        if (!SetOverviewChartPoint(points, 1, new Windows.Foundation.Point(512, 30)))
            throw new InvalidOperationException("Overview chart changing a point must write the new value.");
        if (points[1].Y != 30)
            throw new InvalidOperationException("Overview chart changed point was not updated.");
        TrimOverviewChartPoints(points, 1);
        if (points.Count != 1 || points[0].X != 38)
            throw new InvalidOperationException("Overview chart shrinking sample count retained stale points.");

        return "OVERVIEW_CHART_POINT_REUSE_SMOKE_OK retained=2 updated=1 trimmed=1";
    }

    private static string FormatRate(double mbps)
        => mbps >= 100 ? $"{mbps:0} Mb/s" : mbps >= 10 ? $"{mbps:0.0} Mb/s" : $"{mbps:0.00} Mb/s";


    // Display a label from the same successful-NIC sample as the total rates.
    // Multiple adapters must not be misidentified as the first enumerated NIC.
    internal static string FormatOverviewNetworkAdapterLabel(int count, string? singleName) =>
        count <= 0 ? "Síť odpojena" : count == 1
            ? (string.IsNullOrWhiteSpace(singleName) ? "Připojení" : singleName)
            : count < 5 ? $"{count} aktivní rozhraní" : $"{count} aktivních rozhraní";


    // Format the four footers only when their actual data or native visual
    // target changes; the four fill bars still update on every 2-second tick.
    // Missing/nonfinite input must not send NaN/Infinity into WinUI Width.
}
