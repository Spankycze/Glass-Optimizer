using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

internal sealed partial class DesktopUpdateNotificationWindow : Window
{

    private (Grid Root, StackPanel Body) BuildUpdateNotificationLayout(string title)
    {
        var root = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 18, 22, 29)),
            Padding = new Thickness(6),
            RequestedTheme = ElementTheme.Dark
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            // Quiet neutral edge, no bright blue decorative border.
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 64, 64, 64)),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 28, 34, 44)),
            Padding = new Thickness(0)
        };
        root.Children.Add(card);

        var body = new StackPanel { Spacing = 5 };

        card.Child = new Border { Padding = new Thickness(14, 10, 14, 10), Child = body };

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
        var logo = new Image
        {
            Width = 36,
            Height = 36,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (File.Exists(logoPath))
            logo.Source = new BitmapImage(new Uri(logoPath))
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = 36
            };
        header.Children.Add(new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 48, 48)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 80, 80, 80)),
            BorderThickness = new Thickness(1),
            Child = logo
        });

        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 244, 249, 252))
        });
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        body.Children.Add(header);
        return (root, body);
    }

    private (TextBlock Status, TextBlock Percent) BuildUpdateStatusRow(StackPanel body)
    {
        var statusRow = new Grid();
        statusRow.ColumnDefinitions.Add(new ColumnDefinition());
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var status = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 206, 206, 206)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var percent = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 83, 252, 24)),
            Margin = new Thickness(10, 0, 0, 0)
        };
        statusRow.Children.Add(status);
        Grid.SetColumn(percent, 1);
        statusRow.Children.Add(percent);
        body.Children.Add(statusRow);
        return (status, percent);
    }

    private (Border Track, Border Fill, TextBlock Detail) BuildUpdateProgressArea(StackPanel body)
    {
        var track = new Border
        {
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 20, 36, 24)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 75, 54)),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var fill = new Border
        {
            Width = 0,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 83, 252, 24)),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        track.Child = fill;
        body.Children.Add(track);

        var detail = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 206, 206, 206)),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        };
        body.Children.Add(detail);
        return (track, fill, detail);
    }

    private (Button Primary, Button Secondary) BuildUpdateButtons(StackPanel body)
    {
        var buttons = new Grid { ColumnSpacing = 9 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        var secondary = BuildButton("Později", false);
        var primary = BuildButton("Stáhnout", true);
        secondary.Click += (_, _) =>
        {
            if (_busy) _cts.Cancel();
            Close();
        };
        primary.Click += (_, _) => SafeTaskService.Forget(
            OnPrimaryAsync(),
            "update",
            "Desktop update notification action");
        buttons.Children.Add(secondary);
        Grid.SetColumn(primary, 1);
        buttons.Children.Add(primary);
        body.Children.Add(buttons);
        return (primary, secondary);
    }
}

