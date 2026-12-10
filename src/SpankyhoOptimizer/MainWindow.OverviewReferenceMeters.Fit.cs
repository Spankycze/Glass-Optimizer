using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static ReferenceOverviewHeights ReferenceFitHeights(
        double viewport, double content, double plot, double spark, double info,
        int gaugeRows = 2)
    {
        if (!double.IsFinite(viewport) || !double.IsFinite(content) ||
            !double.IsFinite(plot) || !double.IsFinite(spark) ||
            !double.IsFinite(info) || viewport <= 0 || content <= 0 || gaugeRows < 1)
            return new(ReferenceBasePlotHeight, ReferenceBaseSparkHeight, ReferenceBaseInfoHeight);

        double naturalContent = content
            - Math.Max(0, plot - ReferenceBasePlotHeight)
            - gaugeRows * Math.Max(0, spark - ReferenceBaseSparkHeight)
            - Math.Max(0, info - ReferenceBaseInfoHeight);
        double free = Math.Max(0, viewport - naturalContent - 6);
        return new(ReferenceBasePlotHeight + free * .40,
            ReferenceBaseSparkHeight + free * .44 / gaugeRows,
            ReferenceBaseInfoHeight + free * .16);
    }

    private bool FitReferenceOverviewToViewport(double viewport, double content)
    {
        if (_section != "overview" || _referenceCpuPlotHost == null ||
            _referencePlotYTicksHost == null ||
            _referencePlotYTickLabels is not { Length: 5 } ||
            _referenceNetworkPlotHost == null || _referenceTemperatureRoot == null ||
            _cpuGauge?.ReferenceSparkRow == null || _ramGauge?.ReferenceSparkRow == null ||
            _gpuGauge?.ReferenceSparkRow == null || _diskGauge?.ReferenceSparkRow == null ||
            _overviewTelemetryGrid is not { Children.Count: 6 } ||
            _overviewInfoCardsGrid is not { Children.Count: 3 })
            return false;

        int gaugeRows = _overviewTelemetryGrid.RowDefinitions.Count;
        if (_referenceBaseGaugeRowHeights == null ||
            _referenceBaseGaugeRowHeights.Length != gaugeRows)
        {
            var actualRows = new double[gaugeRows];
            for (int i = 0; i < gaugeRows; i++)
            {
                actualRows[i] = _overviewTelemetryGrid.RowDefinitions[i].ActualHeight;
                if (actualRows[i] <= 0) return false;
            }
            _referenceBaseGaugeRowHeights = actualRows;
        }

        double currentPlot = _referenceCpuPlotHost.Height;
        double currentSpark = _cpuGauge.SparkHost.Height;
        double currentInfo = _overviewInfoCardsGrid.MinHeight;
        var target = ReferenceFitHeights(viewport, content, currentPlot, currentSpark, currentInfo, gaugeRows);
        return FitReferenceOverviewToViewportPhase(gaugeRows, currentPlot, currentSpark, currentInfo, target);
    }

    // Windows can transiently report non-finite CPU utilization while a
    // sensor initializes. Never send invalid points to native WinUI geometry.
    private static double ReferenceFiniteCpuPercent(double percent) =>
        double.IsFinite(percent) ? Math.Clamp(percent, 0d, 100d) : 0d;

    private static double ReferencePlotTimeX(DateTime sampleUtc, DateTime rightEdgeUtc, double width) =>
        Math.Clamp((sampleUtc - rightEdgeUtc.AddSeconds(-60)).TotalSeconds / 60d,
            0d, 1d) * Math.Max(0, width - 2);

    private static bool ReferenceGridNeedsResize(double width, double height,
        double lastWidth, double lastHeight) =>
        width != lastWidth || height != lastHeight;

    private void RenderReferenceMainPlot()
    {
        if (_referenceCpuPlotHost == null || _referenceCpuPlot == null ||
            _referenceCpuGlow == null || _referenceCpuArea == null) return;
        double w = _referenceCpuPlotHost.ActualWidth;
        if (w < 10) return;
        double h = Math.Max(ReferenceBasePlotHeight, _referenceCpuPlotHost.ActualHeight);
        if (ReferenceGridNeedsResize(w, h, _referenceGridWidth, _referenceGridHeight))
        {
            for (int i = 0; i < _referencePlotGridLines.Count; i++)
            {
                var l = _referencePlotGridLines[i];
                l.X1 = 0; l.X2 = w;
                l.Y1 = l.Y2 = i * (h - 2) / 4;
            }
            for (int i = 0; i < _referenceVerticalGridLines.Count; i++)
            {
                double x = (i + 1d) * w / 40d;
                _referenceVerticalGridLines[i].StartPoint = new Windows.Foundation.Point(x, 0);
                _referenceVerticalGridLines[i].EndPoint = new Windows.Foundation.Point(x, h);
            }
            _referenceGridWidth = w; _referenceGridHeight = h;
        }

        DateTime rightEdge = DateTime.UtcNow;
        int end = _overviewPerfHistory.Count;
        int first = end;
        DateTime cutoff = rightEdge.AddSeconds(-60);
        while (first > 0 && _overviewPerfHistory[first - 1].Utc >= cutoff) first--;
        first = Math.Max(first, end - 60);
        RenderReferenceCpuHistorySegments(_overviewPerfHistory, first, rightEdge, w, h,
            _referenceRawPlotPoints, _referenceCpuPlot, _referenceCpuGlow, _referenceCpuArea);
        _referenceLastPlotUtc = end == 0 ? default : _overviewPerfHistory[^1].Utc;
    }

    // Preserve Catmull-Rom smoothing only inside consecutive valid samples.
    // Missing native readings and sleep/resume gaps must not be bridged with
    // fabricated curves or filled areas. All 3 paths reuse native figures.
    private static void RenderReferenceCpuHistorySegments(
        IReadOnlyList<OverviewPerfSample> history, int first, DateTime rightEdge,
        double w, double h, List<Windows.Foundation.Point> raw,
        OverviewSegmentedChart plot, OverviewSegmentedChart glow, OverviewSegmentedChart area)
    {
        plot.Reset(); glow.Reset(); area.Reset();
        raw.Clear();
        double bottom = h - 3;
        DateTime lastValid = default;
        for (int i = Math.Max(0, first); i < history.Count; i++)
        {
            var item = history[i];
            bool valid = item.Cpu is { } v && double.IsFinite(v);
            bool gap = lastValid != default &&
                (item.Utc <= lastValid || item.Utc - lastValid > TimeSpan.FromSeconds(8));
            if (!valid || gap)
            {
                AppendReferenceSmoothCpuRun(raw, bottom, plot, glow, area);
                raw.Clear();
                lastValid = default;
            }
            if (!valid) continue;
            double x = ReferencePlotTimeX(item.Utc, rightEdge, w);
            double y = bottom - ReferenceFiniteCpuPercent(item.Cpu!.Value) * (h - 7) / 100;
            raw.Add(new Windows.Foundation.Point(x, y));
            lastValid = item.Utc;
        }
        AppendReferenceSmoothCpuRun(raw, bottom, plot, glow, area);
        raw.Clear();
    }


    private const int ReferenceOverviewDetailsCardCount = 3;


}