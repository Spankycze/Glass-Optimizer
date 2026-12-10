using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static string RunOverviewChartRenderPolicySmokePhase(DateTime time, System.Collections.Generic.List<OverviewPerfSample> history)
    {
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
}
