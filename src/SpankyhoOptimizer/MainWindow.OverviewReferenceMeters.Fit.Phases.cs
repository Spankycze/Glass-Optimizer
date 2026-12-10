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

    private bool FitReferenceOverviewToViewportPhase(int gaugeRows, double currentPlot, double currentSpark, double currentInfo, ReferenceOverviewHeights target)
    {
        if (Math.Abs(target.Plot - currentPlot) < .75 &&
            Math.Abs(target.Spark - currentSpark) < .75 &&
            Math.Abs(target.Info - currentInfo) < .75)
            return false;

        _referenceCpuPlotHost.Height = target.Plot;
        _referencePlotYTicksHost.Height = target.Plot;
        for (int i = 0; i < _referencePlotYTickLabels.Length; i++)
            Canvas.SetTop(_referencePlotYTickLabels[i], i * (target.Plot - 16) / 4);

        foreach (var gauge in new[] { _cpuGauge, _ramGauge, _gpuGauge, _diskGauge })
        {
            if (gauge == null) continue;
            gauge.SparkHost.Height = target.Spark;
            gauge.ReferenceSparkRow!.Height = new GridLength(target.Spark);
        }
        double extraPerRow = target.Spark - ReferenceBaseSparkHeight;
        for (int i = 0; i < gaugeRows; i++)
            _overviewTelemetryGrid.RowDefinitions[i].Height =
                new GridLength(_referenceBaseGaugeRowHeights[i] + extraPerRow);
        _referenceNetworkPlotHost.Height = ReferenceBaseNetworkHeight + extraPerRow;
        _referenceTemperatureRoot.Spacing = 10 + extraPerRow / 2;

        _overviewInfoCardsGrid.MinHeight = target.Info;
        _overviewInfoCardsGrid.MaxHeight = target.Info + 4;
        // Additional data are already fetched in the normal Overview snapshot.
        // Show them only when there is room, never create a new worker.
        bool expanded = target.Info >= 90;
        if (_overviewTextRefs != null)
            _overviewTextRefs.Power.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (_overviewDriverStatusText != null)
            _overviewDriverStatusText.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (_overviewInlineSecondHistory != null)
            _overviewInlineSecondHistory.Visibility = target.Info >= 96 ?
                Visibility.Visible : Visibility.Collapsed;
        return true;
    }
}
