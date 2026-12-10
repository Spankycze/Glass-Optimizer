using System;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

internal sealed partial class DesktopStatusNotificationWindow : Window
{

    private (Grid Root, Border Card, Grid Row) BuildStatusNotificationShell()
    {
        var root = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 18, 22, 29)),
            Padding = new Thickness(6),
            RequestedTheme = ElementTheme.Dark
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 64, 64, 64)),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 28, 34, 44))
        };
        root.Children.Add(card);

        var row = new Grid { ColumnSpacing = 11 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var logo = new Image { Width = 30, Height = 30, Stretch = Stretch.Uniform };
        string logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
        if (File.Exists(logoPath))
            logo.Source = new BitmapImage(new Uri(logoPath))
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = 36
            };
        row.Children.Add(new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 48, 48)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 80, 80, 80)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = logo
        });
        return (root, card, row);
    }

    private void BuildStatusNotificationTextPhase(Grid row, string title, string body, string glyph, Windows.UI.Color accent)
    {
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 244, 249, 252)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(36, accent.R, accent.G, accent.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 11,
                Foreground = new SolidColorBrush(accent)
            }
        });
        text.Children.Add(titleRow);
        text.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 12,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 198, 206, 218)),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 4,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
    }

    private DispatcherTimer BuildStatusNotificationClosePhase(Grid root, Border card, Grid row)
    {
        var close = new Button
        {
            Content = new FontIcon
            {
                Glyph = "\uE711",
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 198, 206, 218))
            },
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Top
        };
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 2);
        row.Children.Add(close);

        card.Child = new Border { Padding = new Thickness(13, 11, 11, 11), Child = row };
        Content = root;

        var autoHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AutoHideMs) };
        autoHide.Tick += (_, _) =>
        {
            autoHide.Stop();
            Close();
        };

        Activated += (_, _) => ConfigureWindow();
        Closed += (_, _) =>
        {
            _closed = true;
            autoHide.Stop();
        };
        return autoHide;
    }
}

