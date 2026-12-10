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

    private (Grid Root, RowDefinition SparkRow, TextBlock Trend, TextBlock Value, Canvas SparkHost, Polygon SparkFill, Polyline Spark, Ellipse Dot) BuildReferenceGaugeHeaderPhasePhase(string label, SolidColorBrush accent)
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
}

