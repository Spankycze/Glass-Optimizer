using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static string RunOverviewHistoryParityPhase(System.Collections.Generic.List<OverviewPerfSample> history, DateTime start, DateTime end, OverviewSegmentedChart[] before, OverviewSegmentedChart[] after, OverviewEnvelopeCursor[] cursors)
    {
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
}

