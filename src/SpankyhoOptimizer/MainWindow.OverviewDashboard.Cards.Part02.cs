using System;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void UpdateOverviewNetworkVisuals(double downMbps, double upMbps, bool online)
    {
        if (_overviewNetworkStatusText != null || _overviewNetworkSpeedText != null)
        {
            var key = new OverviewNetworkStripKey(_overviewNetworkStatusText,
                _overviewNetworkSpeedText, downMbps, upMbps, online);
            if (_overviewLastNetworkStripKey != key)
            {
                if (_overviewNetworkStatusText != null)
                    SetOverviewTextIfChanged(_overviewNetworkStatusText,
                        online ? "Aktivní připojení" : "Síť odpojena");
                if (_overviewNetworkSpeedText != null)
                    SetOverviewTextIfChanged(_overviewNetworkSpeedText,
                        $"↓ {FormatRate(downMbps)}      ↑ {FormatRate(upMbps)}");
                _overviewLastNetworkStripKey = key;
            }
        }

        DateTime now = DateTime.UtcNow;
        if (now < _overviewNextNetworkChartUtc) return;
        _overviewNextNetworkChartUtc = now.AddSeconds(4);

        _overviewNetDownSamples.Enqueue(downMbps);
        _overviewNetUpSamples.Enqueue(upMbps);
        while (_overviewNetDownSamples.Count > 14) _overviewNetDownSamples.Dequeue();
        while (_overviewNetUpSamples.Count > 14) _overviewNetUpSamples.Dequeue();

        if (_overviewNetDownLine?.Parent is Canvas chart) RenderOverviewNetworkChart(chart);
    }

    // Detached native WinUI collections: compare old Clear/Add with point-slot
    // reuse, assert identical geometry after steady, rolling, and shrinking
    // samples. This is not a claim about visible FPS.
    internal static string RunOverviewNetworkPointReuseBenchmark()
    {
        const int frames = 360;
        const int maxPoints = 14;
        static (double Ms, long Bytes, int Writes, PointCollection Down, PointCollection Up)
            Sample(bool reuse)
        {
            var down = new PointCollection();
            var up = new PointCollection();
            int writes = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                // Include an unchanged segment, rolling data, then a shorter
                // collection to exercise retained geometry and stale trimming.
                int count = frame >= 320 ? 5 : Math.Min(maxPoints, 1 + frame);
                if (!reuse)
                {
                    down.Clear();
                    up.Clear();
                    writes += 2;
                }
                for (int i = 0; i < count; i++)
                {
                    double x = count == 1 ? 502 : 2 + i * 500d / (count - 1);
                    double yDown = 44 - ((i + (frame / 4)) % 13) * 1.4;
                    double yUp = 46 - ((i * 2 + (frame / 4)) % 13) * 1.2;
                    var nextDown = new Windows.Foundation.Point(x, yDown);
                    var nextUp = new Windows.Foundation.Point(x, yUp);
                    if (reuse)
                    {
                        if (SetOverviewChartPoint(down, i, nextDown)) writes++;
                        if (SetOverviewChartPoint(up, i, nextUp)) writes++;
                    }
                    else
                    {
                        down.Add(nextDown);
                        up.Add(nextUp);
                        writes += 2;
                    }
                }
                if (reuse)
                {
                    int oldDown = down.Count, oldUp = up.Count;
                    TrimOverviewChartPoints(down, count);
                    TrimOverviewChartPoints(up, count);
                    writes += oldDown - down.Count + oldUp - up.Count;
                }
            }
            return (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, writes, down, up);
        }
        var baseline = Sample(false);
        var optimized = Sample(true);
        if (baseline.Down.Count != optimized.Down.Count ||
            baseline.Up.Count != optimized.Up.Count ||
            baseline.Down.Count != 5 || baseline.Up.Count != 5)
            throw new InvalidOperationException("Network chart point count regression.");
        for (int i = 0; i < baseline.Down.Count; i++)
        {
            if (baseline.Down[i] != optimized.Down[i] ||
                baseline.Up[i] != optimized.Up[i])
                throw new InvalidOperationException("Network chart geometry regression.");
        }
        if (optimized.Writes >= baseline.Writes)
            throw new InvalidOperationException("Network chart reuse did not reduce collection writes.");
        return $"OVERVIEW_NETWORK_POINT_REUSE_BENCH_OK frames={frames} " +
            $"baselineWrites={baseline.Writes} reuseWrites={optimized.Writes} " +
            $"baselineMs={baseline.Ms:F3} reuseMs={optimized.Ms:F3} " +
            $"baselineAllocatedB={baseline.Bytes} reuseAllocatedB={optimized.Bytes} " +
            "geometry=identical shrink=true";
    }

    private Border BuildOverviewOptimizerStatusCard(TextBlock activeTweaks, TextBlock uptime)
    {
        activeTweaks.FontSize = 10.75;
        activeTweaks.FontWeight = FontWeights.SemiBold;
        activeTweaks.Foreground = TextPrimaryBrush();
        activeTweaks.TextWrapping = TextWrapping.Wrap;
        activeTweaks.MaxLines = 3;

        uptime.FontSize = 12;
        uptime.FontWeight = FontWeights.SemiBold;
        uptime.Foreground = TextPrimaryBrush();

        var root = new StackPanel { Spacing = 9 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(OverviewGlowIcon("system", 21, RamMetricBrush()));
        head.Children.Add(new TextBlock
        {
            Text = "Stav optimizeru",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        root.Children.Add(head);

        var tweakBox = new Border
        {
            Background = OverviewLiquidInset(),
            BorderBrush = OverviewLiquidEdge(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 8, 10, 8),
            Child = activeTweaks
        };
        root.Children.Add(tweakBox);

        _overviewSystemStatusText = new TextBlock
        {
            Text = _overviewTextRefs?.SystemStatus ?? OverviewSystemLoading,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            FontSize = 10.5,
            Foreground = RamMetricBrush()
        };
        _overviewDriverStatusText = new TextBlock
        {
            Text = _overviewTextRefs?.DriverStatus ?? OverviewDriverLoading,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush()
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_overviewSystemStatusText, "OverviewSystemLoadStatus");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_overviewDriverStatusText, "OverviewDriverLoadStatus");
        root.Children.Add(_overviewSystemStatusText);
        root.Children.Add(_overviewDriverStatusText);

        var uptimeRow = new Grid { ColumnSpacing = 8 };
        uptimeRow.ColumnDefinitions.Add(new ColumnDefinition());
        uptimeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        uptimeRow.Children.Add(new TextBlock
        {
            Text = "Uptime",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(uptime, 1);
        uptimeRow.Children.Add(uptime);
        root.Children.Add(uptimeRow);

        var card = BlackCard(root, 190);
        card.Tag = "OverviewOptimizerStatus";
        return card;
    }

    private static string FormatUptime()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (uptime.TotalDays >= 1) return $"{(int)uptime.TotalDays} d {uptime.Hours} h {uptime.Minutes} min";
        return $"{uptime.Hours} h {uptime.Minutes} min";
    }
}
