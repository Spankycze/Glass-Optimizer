using System;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border BuildBlackTelemetryCardPhase(string label, string subtitle, SolidColorBrush accent, out GaugeRefs refs)
    {
        var body = new StackPanel { Spacing = 10 };
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        var visual = BlackHardwareVisual(label == "CPU" ? "cpu" : label == "GPU" ? "gpu" : label == "RAM" ? "ram" : "nvme",
            label == "CPU" ? 0 : label == "GPU" ? 1 : label == "RAM" ? 2 : 3);
        visual.Width = 38; visual.Height = 38;
        heading.Children.Add(visual);
        heading.Children.Add(new TextBlock { Text = label switch { "CPU" => "Procesor", "GPU" => "Grafika", "RAM" => "Paměť", _ => "Úložiště" },
            FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(heading);
        var status = new TextBlock { Text = "NAČÍTÁM", FontSize = 10.5, Foreground = TextSecondaryBrush() };
        var badge = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(7,4,7,4),
            Background = OverviewLiquidInset(), Child = status, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(badge, 1); header.Children.Add(badge); body.Children.Add(header);

        var secondary = _overviewTextRefs is { } inventory
            ? label switch { "CPU" => inventory.Cpu, "GPU" => inventory.Gpu, "RAM" => inventory.Ram, _ => inventory.Disk }
            : new TextBlock { Text = subtitle };
        secondary.FontSize = 12; secondary.FontWeight = FontWeights.Normal;
        secondary.Foreground = TextSecondaryBrush(); secondary.TextWrapping = TextWrapping.Wrap;
        secondary.MinHeight = 32; secondary.MaxLines = 0; body.Children.Add(secondary);

        var readings = new Grid { ColumnSpacing = 10 };
        readings.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        readings.ColumnDefinitions.Add(new ColumnDefinition());
        var value = new TextBlock { Text = "—", Width = 78, FontSize = 34, FontWeight = FontWeights.Bold,
            Foreground = TextPrimaryBrush(), VerticalAlignment = VerticalAlignment.Center };
        readings.Children.Add(value);
        var sparkHost = new Canvas { Height = 38, MinWidth = 66, Background = ThemeColor(0,0,0,0), IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center };
        var spark = new Polyline { Stroke = accent, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round };
        var dot = new Ellipse { Width = 4, Height = 4, Fill = accent, Visibility = Visibility.Collapsed };
        sparkHost.Children.Add(spark); sparkHost.Children.Add(dot);
        // Keep one native clip geometry for the whole lifetime of this canvas.
        // Allocating and reattaching a RectangleGeometry on every resize makes
        // the compositor rebuild its clip/resource chain needlessly.
        sparkHost.Clip = new RectangleGeometry();
        sparkHost.SizeChanged += (_, e) =>
        {
            if (sparkHost.Clip is not RectangleGeometry clip) return;
            var rect = new Windows.Foundation.Rect(0, 0,
                Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height));
            if (!clip.Rect.Equals(rect)) clip.Rect = rect;
        };
        Grid.SetColumn(sparkHost,1); readings.Children.Add(sparkHost); body.Children.Add(readings);
        var fill = new Border { Width = 0, Height = 3, HorizontalAlignment = HorizontalAlignment.Left,
            Background = accent, CornerRadius = new CornerRadius(2) };
        var track = new Border { Height = 3, MinWidth = 66, Background = OverviewLiquidInset(), CornerRadius = new CornerRadius(2), Child = fill };
        body.Children.Add(track);
        TextBlock Stat(string text) => new() { Text = text, FontSize = 10.5, Foreground = TextSecondaryBrush() };
        var min = Stat("MIN —"); var avg = Stat("AVG —"); var max = Stat("MAX —");
        var stats = new Grid { ColumnSpacing = 5 };
        for (int i=0;i<3;i++) stats.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(avg,1); Grid.SetColumn(max,2);
        stats.Children.Add(min); stats.Children.Add(avg); stats.Children.Add(max); body.Children.Add(stats);
        refs = new GaugeRefs { ValueText=value, SecondaryText=secondary, MinText=min, AvgText=avg, PeakText=max,
            StatusText=status, StatusBadge=badge, Sparkline=spark, EndDot=dot, SparkHost=sparkHost, Fill=fill,
            TrackHost=track, VerticalLevel=false };
        var card = BlackCard(body, 210); card.Tag = "OverviewLiquidTelemetry"; return card;
    }
}

