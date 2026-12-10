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

    private (bool Handled, double Value, int SampleCount, double Peak, double Min) GaugeUpdateLabelsPhase(GaugeRefs refs, double finiteValue)
    {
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
            return (true, value, 0, value, value);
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
        return (false, value, sampleCount, peak, min);
    }
}

