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

    private (Grid Root, RowDefinition SparkRow, TextBlock Trend, TextBlock Value, Canvas SparkHost, Polygon SparkFill, Polyline Spark, Ellipse Dot) BuildReferenceGaugeHeaderPhase(string label, SolidColorBrush accent)
    {
        var root = new Grid { Padding = new Thickness(12, 10, 12, 10), MinHeight = 148 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var sparkRow = new RowDefinition { Height = new GridLength(ReferenceBaseSparkHeight) };
        root.RowDefinitions.Add(sparkRow);
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(ReferenceHeaderIcon(label, accent));
        var trend = ReferenceText("—", 11, accent, true);
        trend.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(trend, 1);
        header.Children.Add(trend);
        root.Children.Add(header);

        var main = new Grid { ColumnSpacing = 6 };
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        main.ColumnDefinitions.Add(new ColumnDefinition());
        var value = ReferenceText("—", 29, accent, true);
        value.VerticalAlignment = VerticalAlignment.Center;
        main.Children.Add(value);
        var sparkHost = new Canvas {
            Height = 42, MinWidth = 68,
            VerticalAlignment = VerticalAlignment.Center,
            Background = ThemeColor(0, 0, 0, 0),
            Clip = new RectangleGeometry(),
            IsHitTestVisible = false
        };
        var sparkFill = new Polygon {
            Fill = new LinearGradientBrush {
                StartPoint = new Windows.Foundation.Point(.5,0),
                EndPoint = new Windows.Foundation.Point(.5,1),
                GradientStops = {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(
                        76,accent.Color.R,accent.Color.G,accent.Color.B), Offset=0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(
                        0,accent.Color.R,accent.Color.G,accent.Color.B), Offset=1 }
                }
            }
        };
        sparkHost.Children.Add(sparkFill);
        var spark = new Polyline { Stroke = accent, StrokeThickness = 2.8,
            StrokeLineJoin = PenLineJoin.Round };
        var dot = new Ellipse { Width = 4, Height = 4, Fill = accent,
            Visibility = Visibility.Collapsed };
        sparkHost.Children.Add(spark);
        sparkHost.Children.Add(dot);
        sparkHost.SizeChanged += (_, e) =>
        {
            if (sparkHost.Clip is RectangleGeometry clip)
                clip.Rect = new Windows.Foundation.Rect(0, 0,
                    Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height));
        };
        Grid.SetColumn(sparkHost, 1); main.Children.Add(sparkHost);
        Grid.SetRow(main, 1); root.Children.Add(main);
        return (root, sparkRow, trend, value, sparkHost, sparkFill, spark, dot);
    }

    private (TextBlock Secondary, Border[] Blocks, Grid BlockGrid, TextBlock Status, Border Badge, Border Filler, TextBlock Min, TextBlock Avg, TextBlock Peak) BuildReferenceGaugeBlocksPhase(Grid root, string label, SolidColorBrush accent)
    {
        string description = label switch {
            "CPU" => "Načítám procesor…",
            "RAM" => "Načítám paměť…",
            "GPU" => "Načítám grafiku…",
            _ => "Aktivita disku"
        };
        var secondary = ReferenceText(description, 10.5, ReferenceColor(196, 218, 240));
        secondary.Margin = new Thickness(0, 0, 0, 5);
        Grid.SetRow(secondary, 2); root.Children.Add(secondary);

        var blockGrid = new Grid { ColumnSpacing = 2, Height = 14,
            VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 22; i++) blockGrid.ColumnDefinitions.Add(new ColumnDefinition());
        var blocks = new Border[22];
        // A brush is a shareable WinUI resource: all 22 borders have the same
        // immutable tint, so there is no reason for 22 native brush objects.
        var segmentBorderBrush = ThemeColor(154, accent.Color.R, accent.Color.G, accent.Color.B);
        for (int i = 0; i < blocks.Length; i++)
        {
            var block = new Border {
                Height = 14, CornerRadius = new CornerRadius(2),
                BorderBrush = segmentBorderBrush,
                BorderThickness = new Thickness(.85),
                Background = accent, Opacity = .27
            };
            blocks[i] = block; Grid.SetColumn(block, i); blockGrid.Children.Add(block);
        }
        Grid.SetRow(blockGrid, 3); root.Children.Add(blockGrid);

        var status = ReferenceText("NAČÍTÁM", 10, ReferenceColor(153, 191, 220));
        status.Visibility = Visibility.Collapsed; // state for diagnostics, no extra badge on reference card
        var badge = new Border { CornerRadius = new CornerRadius(12), Child = status };
        var filler = new Border { Background = accent, Height = 0, Width = 0 };
        var min = ReferenceText("MIN —", 10);
        var avg = ReferenceText("AVG —", 10);
        var peak = ReferenceText("MAX —", 10);
        return (secondary, blocks, blockGrid, status, badge, filler, min, avg, peak);
    }

    private Border BuildReferenceGaugeFinishPhase(Grid root, RowDefinition sparkRow, TextBlock trend, TextBlock value, Canvas sparkHost, Polygon sparkFill, Polyline spark, Ellipse dot, TextBlock secondary, Border[] blocks, Grid blockGrid, TextBlock status, Border badge, Border filler, TextBlock min, TextBlock avg, TextBlock peak, SolidColorBrush accent, string label, out GaugeRefs refs)
    {
        int lastLit = -1;
        double? previous = null;
        Action<double, bool> update = (amount, sparklineChanged) => {
            // The glow fill mirrors the sparkline. Its native PointCollection
            // must not be cleared/rebuilt on an identical two-second sample.
            // A value change, first render, invalidated plot or resize still
            // rebuilds both curve and fill together.
            if (sparklineChanged && spark.Points.Count >= 2)
            {
                double bottom = Math.Max(30, sparkHost.ActualHeight > 0 ?
                    sparkHost.ActualHeight - 1 : 34);
                // Fill and line share the same rolling window. Preserve
                // attached native point slots rather than deleting them.
                var fillPoints = sparkFill.Points;
                SetOverviewChartPoint(fillPoints, 0,
                    new Windows.Foundation.Point(0, bottom));
                int index = 1;
                foreach (var point in spark.Points)
                    SetOverviewChartPoint(fillPoints, index++, point);
                SetOverviewChartPoint(fillPoints, index++,
                    new Windows.Foundation.Point(spark.Points[^1].X, bottom));
                TrimOverviewChartPoints(fillPoints, index);
            }
            int lit = Math.Clamp((int)Math.Round(amount * blocks.Length / 100), 0, blocks.Length);
            ReferenceUpdateSegments(blocks, lit, ref lastLit);
            if (previous is { } prior)
            {
                double delta = amount - prior;
                SetOverviewTextIfChanged(trend,
                    Math.Abs(delta) < .5 ? "→ 0 %" :
                    delta > 0 ? $"↑ {Math.Abs(delta):0} %" : $"↓ {Math.Abs(delta):0} %");
            }
            previous = amount;
        };
        Action resetVisibleState = () =>
        {
            ReferenceUpdateSegments(blocks, 0, ref lastLit);
            SetOverviewTextIfChanged(trend, "—");
            previous = null;
        };
        refs = new GaugeRefs {
            SegmentedLevel = true,
            ResetVisibleState = resetVisibleState,
            ValueText = value, SecondaryText = secondary,
            MinText = min, AvgText = avg, PeakText = peak, StatusText = status,
            StatusBadge = badge, Sparkline = spark, SparkFill = sparkFill, EndDot = dot, SparkHost = sparkHost,
            ReferenceSparkRow = sparkRow,
            Fill = filler, TrackHost = blockGrid, VerticalLevel = false,
            LocalSparkScale = true, VisualUpdater = update
        };

        // Gauge's old continuous-width fill is disconnected: segmented blocks
        // are the real visualization and avoid arbitrary nonresponsive widths.
        var card = ReferenceCard(root, accent: accent);
        card.Tag = "ReferenceOverviewMeter:" + label;
        return card;
    }
}

