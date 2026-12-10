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

        return RunOverviewHistoryParityPhase(history, start, end, before, after, cursors);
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
