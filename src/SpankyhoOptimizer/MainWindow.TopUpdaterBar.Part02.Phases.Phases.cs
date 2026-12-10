using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildTopUpdaterStatusPhase()
    {
        _topUpdaterMatrixBitmap ??= BuildTopUpdaterMatrixBitmap();

        var inkBrush = ThemeColor(TopUpdaterTextColor.A, TopUpdaterTextColor.R, TopUpdaterTextColor.G, TopUpdaterTextColor.B);
        var fontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _topUpdaterStatusText = new TextBlock
        {
            Text = "Aktualizuji",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = inkBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillStartColor, Offset = 0 });
        fillBrush.GradientStops.Add(new GradientStop { Color = TopUpdaterFillEndColor, Offset = 1 });

        _topUpdaterFill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Width = 0,
            Background = fillBrush,
            CornerRadius = new CornerRadius(3)
        };

        _topUpdaterTrack = new Border
        {
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Background = ThemeColor(TopUpdaterTrackColor.A, TopUpdaterTrackColor.R, TopUpdaterTrackColor.G, TopUpdaterTrackColor.B),
            BorderBrush = ThemeColor(TopUpdaterTrackBorderColor.A, TopUpdaterTrackBorderColor.R, TopUpdaterTrackBorderColor.G, TopUpdaterTrackBorderColor.B),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = _topUpdaterFill,
            Visibility = Visibility.Collapsed
        };
        _topUpdaterTrack.SizeChanged += (_, _) => UpdateTopUpdaterFillWidth();

        _topUpdaterRightText = new TextBlock
        {
            Text = "0%",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            FontFamily = fontFamily,
            Foreground = ThemeColor(TopUpdaterAccentTextColor.A, TopUpdaterAccentTextColor.R, TopUpdaterAccentTextColor.G, TopUpdaterAccentTextColor.B),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            MinWidth = 34
        };
    }

    private (Border GlassHighlight, Grid ContentGrid) BuildTopUpdaterContentPhase()
    {
        var contentGrid = new Grid
        {
            Padding = new Thickness(12, 0, 12, 0),
            ColumnSpacing = 9,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_topUpdaterStatusText, 0);
        Grid.SetColumn(_topUpdaterTrack, 1);
        Grid.SetColumn(_topUpdaterRightText, 2);
        contentGrid.Children.Add(_topUpdaterStatusText);
        contentGrid.Children.Add(_topUpdaterTrack);
        contentGrid.Children.Add(_topUpdaterRightText);

        var glassHighlightBrush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.5, 0),
            EndPoint = new Windows.Foundation.Point(0.5, 1)
        };
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(26, 220, 255, 236), Offset = 0 });
        glassHighlightBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 220, 255, 236), Offset = 0.45 });

        var glassHighlight = new Border
        {
            Background = glassHighlightBrush,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(1, 0, 1, 0),
            IsHitTestVisible = false
        };

        _topUpdaterHoverLayer = new Border
        {
            Background = ThemeColor(255, 111, 240, 162),
            Opacity = 0,
            CornerRadius = new CornerRadius(14),
            IsHitTestVisible = false
        };
        return (glassHighlight, contentGrid);
    }
}

