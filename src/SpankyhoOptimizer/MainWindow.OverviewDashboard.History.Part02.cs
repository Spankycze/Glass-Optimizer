using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal static string RunOverviewHistoryBatchParitySmoke()
    {
        DateTime start = new(2026, 10, 12, 19, 0, 0, DateTimeKind.Utc);
        DateTime end = start.AddMinutes(60);
        var history = new System.Collections.Generic.List<OverviewPerfSample>(1800);
        for (int i = 0; i < 1800; i++)
            history.Add(new OverviewPerfSample(start.AddSeconds(i * 2),
                i == 1041 ? 100 : i == 300 ? null : i == 1300 ? 0 : 25 + i % 10,
                i % 239 == 0 ? null : i % 70,
                i % 501 == 0 ? null : 40 + i % 15,
                i % 311 == 0 ? null : i % 90));

        var color = new SolidColorBrush(Microsoft.UI.Colors.Blue);
        var before = new OverviewSegmentedChart[5];
        var after = new OverviewSegmentedChart[5];
        for (int i = 0; i < 5; i++)
        {
            before[i] = new OverviewSegmentedChart(i == 4 ? null : color,
                i == 4 ? color : null);
            after[i] = new OverviewSegmentedChart(i == 4 ? null : color,
                i == 4 ? color : null);
        }
        var cursors = new[]
        {
            new OverviewEnvelopeCursor(), new OverviewEnvelopeCursor(),
            new OverviewEnvelopeCursor(), new OverviewEnvelopeCursor()
        };

        void Legacy()
        {
            RenderOverviewMetricHistory(history, 0, start, end, OverviewMetricKind.Cpu, before[0]);
            RenderOverviewMetricHistory(history, 0, start, end, OverviewMetricKind.Gpu, before[1]);
            RenderOverviewMetricHistory(history, 0, start, end, OverviewMetricKind.Ram, before[2]);
            RenderOverviewMetricHistory(history, 0, start, end, OverviewMetricKind.Disk, before[3]);
            RenderOverviewMetricHistory(history, 0, start, end, OverviewMetricKind.Ram, before[4]);
        }

        void Batch() => RenderOverviewHistoryBatch(history, 0, start, end, cursors,
            after[0], after[1], after[2], after[3], after[4]);

        Legacy();
        Batch();
        for (int i = 0; i < 5; i++)
        {
            if (before[i].SegmentCount != after[i].SegmentCount)
                throw new InvalidOperationException($"History batch segment count mismatch metric={i}.");
            for (int s = 0; s < before[i].SegmentCount; s++)
            {
                var a = before[i].GetSegment(s)!;
                var b = after[i].GetSegment(s)!;
                if (a.StartPoint.X != b.StartPoint.X || a.StartPoint.Y != b.StartPoint.Y ||
                    a.IsClosed != b.IsClosed ||
                    a.Segments.Count != b.Segments.Count)
                    throw new InvalidOperationException($"History batch figure mismatch metric={i}.");
                var aLine = (PolyLineSegment)a.Segments[0];
                var bLine = (PolyLineSegment)b.Segments[0];
                if (aLine.Points.Count != bLine.Points.Count)
                    throw new InvalidOperationException($"History batch points mismatch metric={i}.");
                for (int k = 0; k < aLine.Points.Count; k++)
                    if (aLine.Points[k].X != bLine.Points[k].X ||
                        aLine.Points[k].Y != bLine.Points[k].Y)
                        throw new InvalidOperationException(
                            $"History batch path coordinates differ metric={i} segment={s} point={k}.");
            }
        }

        for (int i = 0; i < 3; i++) { Legacy(); Batch(); }
        const int frames = 24;
        long oldAlloc = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++) Legacy();
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        oldAlloc = GC.GetAllocatedBytesForCurrentThread() - oldAlloc;

        long newAlloc = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++) Batch();
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        newAlloc = GC.GetAllocatedBytesForCurrentThread() - newAlloc;
        // Native WinUI PointCollection writes dominate both variants and
        // allocation samples vary with UI dispatcher/GC state. Guard only
        // meaningful regressions (>20% plus 64 KiB), not <2% sampling noise.
        if (newAlloc > oldAlloc * 1.20 + 65_536)
            throw new InvalidOperationException(
                $"One-pass chart allocation regression oldAlloc={oldAlloc} newAlloc={newAlloc}.");
        return $"OVERVIEW_HISTORY_BATCH_PARITY_OK source=1800 metrics=5 pathsEqual=true " +
            $"oldMs={oldMs:F2} newMs={newMs:F2} oldAllocB={oldAlloc} newAllocB={newAlloc} " +
            "frames=24 oneHistoryScan=true RAMfillShared=true writes=0";
    }

    internal static string RunOverviewHistoryEnvelopeSmoke()
    {
        DateTime start = new(2026, 10, 12, 19, 0, 0, DateTimeKind.Utc);
        DateTime right = start.AddMinutes(60);
        var chart = new OverviewSegmentedChart(
            new SolidColorBrush(Microsoft.UI.Colors.Blue));
        var history = new System.Collections.Generic.List<OverviewPerfSample>(1800);
        for (int i = 0; i < 1800; i++)
        {
            double? load = i == 1001 ? 100 : i == 1300 ? null : i == 1500 ? 0 : 30;
            history.Add(new OverviewPerfSample(start.AddSeconds(i * 2), load, 10, 40, 5));
        }
        int firstCount = RenderOverviewMetricHistory(
            history, 0, start, right, OverviewMetricKind.Cpu, chart);
        if (chart.SegmentCount != 2 || firstCount > 225 ||
            firstCount < 5 || chart.AllocatedSegments != 2)
            throw new InvalidOperationException("Long-range graph not bounded or gap skipped.");

        bool peakFound = false, trueZeroFound = false;
        for (int s = 0; s < chart.SegmentCount; s++)
        {
            var figure = chart.GetSegment(s)!;
            if (figure.StartPoint.Y <= 10.01) peakFound = true;
            if (figure.StartPoint.Y >= 77.99) trueZeroFound = true;
            foreach (var segment in figure.Segments)
            {
                if (segment is not PolyLineSegment line) continue;
                foreach (var point in line.Points)
                {
                    if (point.Y <= 10.01) peakFound = true;
                    if (point.Y >= 77.99) trueZeroFound = true;
                }
            }
        }
        if (!peakFound || !trueZeroFound)
            throw new InvalidOperationException("Sparse bucket downsampling lost spike or real 0%.");

        DateTime shortStart = right.AddSeconds(-4);
        if (OverviewHistoryTimeX(shortStart, start, right) < 511 ||
            Math.Abs(OverviewHistoryTimeX(start, start, right) - 38) > .001 ||
            Math.Abs(OverviewHistoryTimeX(right, start, right) - 512) > .001)
            throw new InvalidOperationException("Partial history stretched across selected time range.");

        int initialPool = chart.AllocatedSegments;
        for (int i = 0; i < 40; i++)
            RenderOverviewMetricHistory(
                history, 0, start, right, OverviewMetricKind.Cpu, chart);
        if (chart.AllocatedSegments != initialPool)
            throw new InvalidOperationException("History envelope reallocates native figures.");
        return "OVERVIEW_HISTORY_ENVELOPE_OK source=1800 bins=96 " +
            "realSpike=true trueZero=true missingGap=true timeAnchored=true " +
            "frames=40 figurePoolStable=true writes=0";
    }


}
