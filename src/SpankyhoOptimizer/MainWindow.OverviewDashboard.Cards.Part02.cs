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
        return RunOverviewNetworkPointReuseBenchmarkPhase();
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
