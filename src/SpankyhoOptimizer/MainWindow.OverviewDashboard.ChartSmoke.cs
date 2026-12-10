using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal static string RunOverviewRamValiditySmoke()
    {
        return RunOverviewRamValiditySmokePhase();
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
        return RunOverviewHistoryLookupBenchmarkPhase();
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
        return RunOverviewChartRenderPolicySmokePhase2(time, pixel60m);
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
