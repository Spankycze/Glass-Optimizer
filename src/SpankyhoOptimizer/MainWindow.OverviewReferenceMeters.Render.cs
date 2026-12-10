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
    // The telemetry tick already calculates the peak for its 22 segments.
    // Reuse it for the sparkline instead of scanning the same queue twice.
    // Resizing alone still recomputes the peak from retained samples.
    private static bool ReferenceNetworkSparkNeedsRedraw(int steadySamples,
        int historyCount, int renderedPoints, double width, double height,
        double lastWidth, double lastHeight) =>
        steadySamples < 30 || historyCount != 30 || renderedPoints != 30 ||
        width != lastWidth || height != lastHeight;

    private void RenderReferenceNetworkSpark(Canvas chart, double? measuredPeak = null)
    {
        if (_referenceNetworkSpark == null || _referenceNetworkHistory.Count == 0) return;
        double width = chart.ActualWidth;
        if (width < 10) return;
        double height = chart.ActualHeight;
        if (!ReferenceNetworkSparkNeedsRedraw(_referenceNetworkSteadySamples,
                _referenceNetworkHistory.Count, _referenceNetworkSpark.Points.Count,
                width, height, _referenceNetworkLastSparkWidth, _referenceNetworkLastSparkHeight))
            return;
        double max = measuredPeak ?? Math.Max(1, _referenceNetworkHistory.Max());
        // This is the VISIBLE sixth meter, not the legacy network detail plot.
        // Updating retained PointCollection slots avoids a Clear + 30 Add
        // native WinUI notifications on each fluctuating two-second sample.
        var points = _referenceNetworkSpark.Points;
        int i = 0, n = _referenceNetworkHistory.Count;
        foreach(var value in _referenceNetworkHistory){
            double x = n == 1 ? width-2 : 2 + (width-4)*i/(n-1d);
            SetOverviewChartPoint(points, i, new Windows.Foundation.Point(x,
                (height-2) - Math.Clamp(value/max,0,1)*Math.Max(2,height-7)));
            i++;
        }
        TrimOverviewChartPoints(points, n);
        _referenceNetworkLastSparkWidth = width;
        _referenceNetworkLastSparkHeight = height;
    }

    // Detached WinUI microbenchmark for the visible sixth Overview meter.
    // The same 30-point geometry is fed to the former Clear+Add renderer and
    // the retained-slot renderer; no GUI screenshots or real network changes.
    internal static string RunReferenceNetworkSparkReuseBenchmark()
    {
        return RunReferenceNetworkSparkReuseBenchmarkPhase();
    }

    private Border BuildReferenceTemperatureCard()
    {
        return BuildReferenceTemperatureCardPhase();
    }

    private void UpdateReferenceTemperature(double? cpuC, double? gpuC,
        double? boardC, int? fanRpm)
    {
        if (_referenceGpuTemperature==null || _referenceCpuTemperature==null ||
            _referenceTempBlocks==null) return;
        var state = new TemperatureVisualState(cpuC, gpuC, boardC, fanRpm);
        if (_referenceLastRenderedTemperature == state) return;
        _referenceLastRenderedTemperature = state;
        SetOverviewTextIfChanged(_referenceCpuTemperature, cpuC is { } a ? $"{a:0} °C" : "—");
        SetOverviewTextIfChanged(_referenceGpuTemperature, gpuC is { } b ? $"{b:0} °C" : "—");
        SetOverviewTextIfChanged(_referenceBoardTemperature!,
            boardC is { } board ? $"{board:0} °C" : "—");
        if (_referenceSensorStatusText != null)
        {
            int count = OverviewTemperatureReadingPolicy.AvailableSensorCount(cpuC, gpuC, boardC);
            SetOverviewTextIfChanged(_referenceSensorStatusText,
                count == 0 ? "● Senzory: nedostupné" : $"● Senzory: {count}/3 dostupné");
        }
        if (_referenceFanTelemetryText != null)
            SetOverviewTextIfChanged(_referenceFanTelemetryText,
                fanRpm is { } rpm ? $"Ventilátory: {rpm:0} RPM" : "Ventilátory: —");
        for(int j=0;j<3;j++)
        {
            double? value = j == 0 ? gpuC : j == 1 ? cpuC : boardC;
            int lit=value.HasValue ? Math.Clamp((int)Math.Round(value.Value*7/100),0,7):0;
            // The 7 native opacity reads depend on the lit bucket, not on
            // each raw 2s temperature sample. Refresh on rebuild or bucket change.
            if (_referenceTemperatureLastLit[j] == lit) continue;
            for(int k=0;k<7;k++){
                double target=k<lit?.94:.13;
                if(Math.Abs(_referenceTempBlocks[j][k].Opacity-target)>.01)
                    _referenceTempBlocks[j][k].Opacity=target;
            }
            _referenceTemperatureLastLit[j] = lit;
        }
    }

    private static double ReferenceSafeRate(double rate) =>
        double.IsFinite(rate) ? Math.Max(0, rate) : 0;

    private static double ReferenceNetworkTotal(double down, double up, bool online)
    {
        if (!online) return 0;
        double total = ReferenceSafeRate(down) + ReferenceSafeRate(up);
        return double.IsFinite(total) ? total : 0;
    }


    private readonly List<Line> _referencePlotGridLines=new();

    // Distribute unused viewport height between the 60s chart, BOTH gauge
    // rows and the inline information row. Subtract our previous additions
    // first, so a repeated pass or window resize cannot keep growing content.
    private readonly record struct ReferenceOverviewHeights(double Plot, double Spark, double Info);
}
