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

    private bool GaugePaintSparkPhase(GaugeRefs refs, double value, int sampleCount, double peak, double min, bool refreshSpark)
    {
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
        return needsSparkPaint;
    }
}

