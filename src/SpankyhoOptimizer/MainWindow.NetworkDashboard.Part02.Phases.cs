using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void RenderDnsDashboardChartPhase(StackPanel host, System.Collections.Generic.List<DnsBenchmarkResult> top)
    {
        if (top.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = "Po benchmarku se tady zobrazí graf nejlepších resolverů.",
                FontSize = 11,
                Foreground = TextSecondaryBrush(),
                Margin = new Thickness(0, 4, 0, 6)
            });
            foreach (double width in new[] { 190d, 154d, 128d, 104d, 82d })
                host.Children.Add(new Border { Width = width, Height = 7, CornerRadius = new CornerRadius(4), Background = AccentSoftBrush(), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 3), Opacity = .45 });
            return;
        }

        foreach (var item in top)
        {
            var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock { Text = item.Name, FontSize = 10.5, Foreground = TextPrimaryBrush(), TextTrimming = TextTrimming.CharacterEllipsis });
            var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush(), VerticalAlignment = VerticalAlignment.Center };
            var fill = new Border
            {
                Width = Math.Max(18, Math.Min(170, item.OverallScore * 1.7)),
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = AccentBrush(),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            track.Child = fill;
            Grid.SetColumn(track, 1); row.Children.Add(track);
            var value = new TextBlock { Text = $"{item.AverageMs:0.0} ms", FontSize = 10.5, Foreground = TextSecondaryBrush(), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(value, 2); row.Children.Add(value);
            host.Children.Add(row);
        }
    }
}
