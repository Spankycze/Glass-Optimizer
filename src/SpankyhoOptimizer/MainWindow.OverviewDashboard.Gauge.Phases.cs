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

    private void GaugeHandleMissingSample(GaugeRefs refs)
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

    private (bool Handled, double Value, int SampleCount, double Peak, double Min) GaugeUpdateLabels(GaugeRefs refs, double finiteValue)
    {
        return GaugeUpdateLabelsPhase(refs, finiteValue);
    }

    private void GaugeUpdateAppearance(GaugeRefs refs, double value)
    {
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
    }

    private bool GaugePaintSpark(GaugeRefs refs, double value, int sampleCount, double peak, double min, bool refreshSpark)
    {
        return GaugePaintSparkPhase(refs, value, sampleCount, peak, min, refreshSpark);
    }

    private void GaugeFinishUpdate(GaugeRefs refs, double value, bool needsSparkPaint)
    {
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
}

