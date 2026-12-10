using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void AnimateGauge(GaugeRefs? refs, double? rawValue, bool refreshSpark = true)
    {
        if (refs == null) return;
        if (rawValue is not { } finiteValue || !double.IsFinite(finiteValue))
        {
            if (refs.MissingSamples == 0)
            {
                // Do this only once per outage, not on every 2-second tick.
                // Otherwise stale graph points and previously lit segments imply
                // a currently available sensor that no longer has a reading.
                refs.Samples.Clear();
                refs.Sparkline.Points.Clear();
                refs.SparkFill?.Points.Clear();
                refs.LastSparkValue = double.NaN;
                refs.ConsecutiveSameSamples = 0;
                refs.LastSparkWidth = refs.LastSparkHeight = double.NaN;
                refs.ResetVisibleState?.Invoke();
            }
            SetOverviewTextIfChanged(refs.ValueText, "—");
            if (Math.Abs(refs.ValueText.Opacity - 0.55) > 0.01)
                refs.ValueText.Opacity = 0.55;
            SetOverviewTextIfChanged(refs.MinText, "MIN —");
            SetOverviewTextIfChanged(refs.AvgText, "AVG —");
            SetOverviewTextIfChanged(refs.PeakText, "MAX —");
            refs.LastValueLabel = refs.LastMinLabel = refs.LastAvgLabel = refs.LastPeakLabel = double.NaN;
            refs.MissingSamples++;
            int missingAppearance = refs.MissingSamples < 3 ? 3 : 4;
            if (refs.SparkHost.Visibility != Visibility.Collapsed)
                refs.SparkHost.Visibility = Visibility.Collapsed;
            if (refs.LastAppearance != missingAppearance)
            {
                SetOverviewTextIfChanged(refs.StatusText,
                    missingAppearance == 3 ? "NA\u010c\u00cdT\u00c1M" : "NEDOSTUPN\u00c9");
                refs.StatusText.Foreground = TextSecondaryBrush();
                refs.StatusBadge.BorderBrush = BorderThemeBrush();
                refs.StatusBadge.Background = OverviewLiquidInset();
                refs.LastAppearance = missingAppearance;
            }
            if (refs.EndDot.Visibility != Visibility.Collapsed)
                refs.EndDot.Visibility = Visibility.Collapsed;
            return;
        }

        double value = Math.Clamp(finiteValue, 0, 100);
        // Once the 30-sample window has settled at one value, repeating that
        // value changes neither visible text, statistics, trend, fill, bars,
        // nor sparkline geometry. Skip all native setters/queue enumeration,
        // while still detecting a resized or externally invalidated plot.
        // The next different sample takes the original full update path.
        if (refs.MissingSamples == 0 &&
            refs.ConsecutiveSameSamples >= 30 &&
            refs.LastSparkValue == value &&
            refs.Samples.Count == 30 &&
            refs.LastAppearance == (value >= 85 ? 2 : value >= 45 ? 1 : 0) &&
            refs.Sparkline.Points.Count == 30 &&
            (refs.SparkFill == null || refs.SparkFill.Points.Count == 32) &&
            refs.LastSparkWidth ==
                (refs.SparkHost.ActualWidth > 1 ? Math.Max(1, refs.SparkHost.ActualWidth - 4) : 230) &&
            refs.LastSparkHeight ==
                Math.Max(24, refs.SparkHost.ActualHeight > 1 ? refs.SparkHost.ActualHeight : 38) &&
            refs.SparkHost.Visibility == Visibility.Visible &&
            refs.EndDot.Visibility == Visibility.Visible)
            return;
        refs.MissingSamples = 0;
        if (refs.ValueText.Opacity < 0.99)
            refs.ValueText.Opacity = 1.0;
        if (refs.SparkHost.Visibility != Visibility.Visible)
            refs.SparkHost.Visibility = Visibility.Visible;
        double roundedValue = Math.Round(value);
        if (refs.LastValueLabel != roundedValue)
        {
            SetOverviewTextIfChanged(refs.ValueText, $"{value:0}%");
            refs.LastValueLabel = roundedValue;
        }
        refs.CurrentValue = value;
        refs.ConsecutiveSameSamples = value == refs.LastSparkValue
            ? Math.Min(30, refs.ConsecutiveSameSamples + 1) : 1;
        refs.LastSparkValue = value;

        refs.Samples.Enqueue(value);
        while (refs.Samples.Count > 30) refs.Samples.Dequeue();
        double sum = 0;
        double min = 100;
        double peak = 0;
        int sampleCount = 0;
        foreach (double sample in refs.Samples)
        {
            sum += sample;
            min = Math.Min(min, sample);
            peak = Math.Max(peak, sample);
            sampleCount++;
        }
        double avg = sampleCount == 0 ? value : sum / sampleCount;
        if (sampleCount == 0) min = value;
        double roundedMin = Math.Round(min), roundedAvg = Math.Round(avg), roundedPeak = Math.Round(peak);
        if (refs.LastMinLabel != roundedMin)
        {
            SetOverviewTextIfChanged(refs.MinText, $"MIN {min:0}%");
            refs.LastMinLabel = roundedMin;
        }
        if (refs.LastAvgLabel != roundedAvg)
        {
            SetOverviewTextIfChanged(refs.AvgText, $"AVG {avg:0}%");
            refs.LastAvgLabel = roundedAvg;
        }
        if (refs.LastPeakLabel != roundedPeak)
        {
            SetOverviewTextIfChanged(refs.PeakText, $"MAX {peak:0}%");
            refs.LastPeakLabel = roundedPeak;
        }

        int appearance = value >= 85 ? 2 : value >= 45 ? 1 : 0;
        if (refs.LastAppearance != appearance)
        {
            // Native TextBlock getter is unnecessary on every rolling sample
            // when the status classification has not changed.
            SetOverviewTextIfChanged(refs.StatusText,
                appearance == 2 ? "HIGH" : appearance == 1 ? "ACTIVE" : "NORMAL");
            refs.StatusText.Foreground = appearance == 2 ? WarningBrush() : TextSecondaryBrush();
            refs.StatusBadge.BorderBrush = appearance == 2 ? WarningBrush() : ButtonVioletBorderBrush();
            refs.StatusBadge.Background = OverviewLiquidInset();
            refs.LastAppearance = appearance;
        }

        double width = refs.SparkHost.ActualWidth > 1 ? Math.Max(1, refs.SparkHost.ActualWidth - 4) : 230;
        double height = Math.Max(24, refs.SparkHost.ActualHeight > 1 ? refs.SparkHost.ActualHeight : 38);
        // A 30-point window of identical samples has identical geometry on
        // every tick. Leave the WinUI PointCollection untouched until a value
        // or size changes, avoiding dozens of native bridge writes per gauge.
        double SparkY(double sample) => refs.LocalSparkScale && sampleCount>=2
            ? 4 + (1 - Math.Clamp(.5 + (sample-(peak+min)/2)/Math.Max(4,peak-min),0,1))*(height-8)
            : height - 4 - sample*(height - 8)/100d;
        bool identicalLine = refs.ConsecutiveSameSamples >= 30 && sampleCount == 30 &&
            refs.Sparkline.Points.Count == sampleCount &&
            (refs.SparkFill == null || refs.SparkFill.Points.Count == sampleCount + 2) &&
            refs.LastSparkWidth == width && refs.LastSparkHeight == height;
        // A 2-second telemetry sample must still update values, rolling stats,
        // trend and LED segments, but the native sparkline + glow fill can
        // share the existing 4-second history cadence. Never defer first paint,
        // sensor-recovery paint or a plot size change.
        bool needsSparkPaint = !identicalLine &&
            (refreshSpark || refs.Sparkline.Points.Count == 0 ||
             (refs.SparkFill != null &&
                 refs.SparkFill.Points.Count != refs.Sparkline.Points.Count + 2) ||
             refs.LastSparkWidth != width || refs.LastSparkHeight != height);
        if (needsSparkPaint)
        {
            // Retain the four live gauge PointCollection slots: avoid a
            // Clear and up to 30 native Add notifications on every sample.
            // Geometry and plot order are unchanged; stale trailing slots
            // are removed when the sample window shrinks.
            var sparkPoints = refs.Sparkline.Points;
            double lastX = 0;
            double lastY = SparkY(value);
            if (sampleCount == 1)
            {
                lastX = width;
                SetOverviewChartPoint(sparkPoints, 0, new Windows.Foundation.Point(0, lastY));
                SetOverviewChartPoint(sparkPoints, 1, new Windows.Foundation.Point(width, lastY));
            }
            else
            {
                int index = 0;
                foreach (double sample in refs.Samples)
                {
                    double x = index * width / (sampleCount - 1);
                    double y = SparkY(sample);
                    SetOverviewChartPoint(sparkPoints, index, new Windows.Foundation.Point(x, y));
                    lastX = x;
                    lastY = y;
                    index++;
                }
            }
            TrimOverviewChartPoints(sparkPoints, sampleCount == 1 ? 2 : sampleCount);
            Canvas.SetLeft(refs.EndDot, Math.Max(0, lastX - refs.EndDot.Width / 2));
            Canvas.SetTop(refs.EndDot, Math.Max(0, lastY - refs.EndDot.Height / 2));
            refs.LastSparkWidth = width;
            refs.LastSparkHeight = height;
            refs.SparklineRedrawCount++;
        }
        if (refs.EndDot.Visibility != Visibility.Visible)
            refs.EndDot.Visibility = Visibility.Visible;

        // Segmented Overview gauges have no attached legacy Fill. Reading the
        // layout and writing Width/Height on that detached Border costs native
        // WinUI work without affecting any pixel. Keep legacy gauge behavior.
        if (!refs.SegmentedLevel)
        {
            if (refs.VerticalLevel)
            {
                double trackHeight = refs.TrackHost.ActualHeight > 1 ? refs.TrackHost.ActualHeight - 8 : 90;
                double targetHeight = Math.Max(0, trackHeight * value / 100d);
                if (Math.Abs(refs.Fill.Height - targetHeight) >= .1)
                    refs.Fill.Height = targetHeight;
            }
            else
            {
                double trackWidth = refs.TrackHost.ActualWidth > 1 ? refs.TrackHost.ActualWidth : 100;
                double targetWidth = Math.Max(0, trackWidth * value / 100d);
                if (Math.Abs(refs.Fill.Width - targetWidth) >= .1)
                    refs.Fill.Width = targetWidth;
            }
        }

        if (refs.ReactiveElement != null)
        {
            double targetOpacity = Math.Clamp(.14 + value / 180d, .14, .72);
            if (Math.Abs(refs.ReactiveElement.Opacity - targetOpacity) >= .001)
                refs.ReactiveElement.Opacity = targetOpacity;
        }
        // Keep live 22-segment levels/trend at 2 seconds even when the native
        // chart's line/fill is deliberately not redrawn on this sample.
        refs.VisualUpdater?.Invoke(value, needsSparkPaint);
    }


    private int _deferredTitleBarVisualsGeneration;


    private volatile bool _windowTelemetryActive = true;


    // Remain asleep while inactive, but resume the existing worker immediately
    // when Overview becomes visible or the app regains focus.
    private readonly SemaphoreSlim _liveMetricsWake = new(0, 1);


    private volatile bool _liveMetricsDiagnosticSuppressSlow;
    private volatile bool _liveMetricsDiagnosticSuppressUi;
    // Only the explicit one-shot CPU audit records native Overview UI phase timings.
    // No extra telemetry, logging or dispatcher work in normal app execution.
    private static readonly bool OverviewUiPhaseAudit = Array.Exists(
        Environment.GetCommandLineArgs(), argument =>
            string.Equals(argument, "--idle-cpu-smoke", StringComparison.OrdinalIgnoreCase));
}
