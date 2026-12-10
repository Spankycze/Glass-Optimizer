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
        const int frames = 360;
        const int sampleMax = 30;
        static (double Ms, long Bytes, int Writes, PointCollection Points)
            Measure(bool reuse)
        {
            var points = new PointCollection();
            int writes = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                // Grow, roll, resize and shrink as on real telemetry/layout.
                int count = frame >= 330 ? 9 : Math.Min(sampleMax, frame + 1);
                double width = frame is >= 120 and < 240 ? 288 : 240;
                if (!reuse) { points.Clear(); writes++; }
                for (int i = 0; i < count; i++)
                {
                    double v = ((i + frame / 3) * 7d) % 43;
                    double x = count == 1 ? width - 2 : 2 + (width - 4) * i / (count - 1d);
                    var next = new Windows.Foundation.Point(x, 31 - v / 43 * 26);
                    if (reuse)
                    {
                        if (SetOverviewChartPoint(points, i, next)) writes++;
                    }
                    else { points.Add(next); writes++; }
                }
                if (reuse)
                {
                    int beforeCount = points.Count;
                    TrimOverviewChartPoints(points, count);
                    writes += beforeCount - points.Count;
                }
            }
            return (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - beforeBytes, writes, points);
        }

        var prior = Measure(false);
        var retained = Measure(true);
        if (prior.Points.Count != 9 || retained.Points.Count != prior.Points.Count)
            throw new InvalidOperationException("Visible network plot size regression.");
        for (int i = 0; i < prior.Points.Count; i++)
            if (prior.Points[i] != retained.Points[i])
                throw new InvalidOperationException("Visible network plot coordinates regressed.");
        if (retained.Writes >= prior.Writes)
            throw new InvalidOperationException("Visible network plot retained-slot updates did not reduce writes.");
        return $"REFERENCE_NETWORK_SPARK_REUSE_BENCH_OK frames={frames} " +
            $"oldWrites={prior.Writes} newWrites={retained.Writes} " +
            $"oldMs={prior.Ms:F3} newMs={retained.Ms:F3} " +
            $"oldAllocatedB={prior.Bytes} newAllocatedB={retained.Bytes} " +
            "geometry=identical resize=true shrink=true";
    }

    private Border BuildReferenceTemperatureCard()
    {
        var root = new StackPanel { Spacing = 10, Padding = new Thickness(12, 10, 12, 10) };
        _referenceTemperatureRoot = root;
        _referenceLastRenderedTemperature = null;
        root.Children.Add(ReferenceHeaderIcon("Teplota / Stav systému", ReferenceColor(64,189,255)));
        var grid = new Grid { ColumnSpacing = 8 };
        for(int j=0;j<3;j++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        string[] labels = {"GPU teplota","CPU balíček","Základní deska"};
        var colors = new[] { ReferenceColor(53,227,173), ReferenceColor(255,150,44),
            ReferenceColor(115,177,255) };
        var values = new TextBlock[3];
        _referenceTempBlocks = new Border[3][];
        Array.Fill(_referenceTemperatureLastLit, -1);
        for(int j=0;j<3;j++){
            var stack = new StackPanel { Spacing = 4 };
            values[j]=ReferenceText("—", 19, colors[j],true);
            stack.Children.Add(values[j]);
            stack.Children.Add(ReferenceText(labels[j],10.5,ReferenceColor(194,216,238)));
            var ticks = new Grid { ColumnSpacing = 2, Height = 10 };
            for(int k=0;k<7;k++)ticks.ColumnDefinitions.Add(new ColumnDefinition());
            _referenceTempBlocks[j]=new Border[7];
            for(int k=0;k<7;k++){
                var cell=new Border { Background=colors[j],Opacity=.16,
                    CornerRadius=new CornerRadius(2.5) };
                _referenceTempBlocks[j][k]=cell;Grid.SetColumn(cell,k);ticks.Children.Add(cell);
            }
            stack.Children.Add(ticks); Grid.SetColumn(stack,j);grid.Children.Add(stack);
        }
        _referenceGpuTemperature=values[0];
        _referenceCpuTemperature=values[1];
        _referenceBoardTemperature=values[2];
        root.Children.Add(grid);
        var bottom=new Grid();
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        var stability=ReferenceText("● Senzory: podle dostupnosti", 10.5,
            ReferenceColor(63,220,167));
        _referenceSensorStatusText=stability;
        bottom.Children.Add(stability);
        var fan=ReferenceText("Ventilátory: —", 10.5, ReferenceColor(90,173,245));
        _referenceFanTelemetryText=fan;
        Grid.SetColumn(fan,1);bottom.Children.Add(fan);
        root.Children.Add(bottom);
        var card=ReferenceCard(root, accent: ReferenceColor(90, 155, 240));
        card.Tag="ReferenceOverviewMeter:Temperature";
        return card;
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
