using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void AddThemeHubCard(
        Grid host,
        int row,
        int column,
        string iconTag,
        string title,
        string description,
        string buttonText,
        Func<Task> action)
    {
        while (host.RowDefinitions.Count <= row)
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(14),
            Background = GlassSurfaceLowBrush(),
            BorderBrush = GlassEdgeBrush(),
            BorderThickness = new Thickness(1),
            Child = SectionIcon(iconTag, 30),
            VerticalAlignment = VerticalAlignment.Center
        });

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        text.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 3
        });
        Grid.SetColumn(text, 1);
        body.Children.Add(text);

        var button = QuickButton(buttonText, action);
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.Margin = new Thickness(0, 12, 0, 0);
        text.Children.Add(button);

        var card = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1.1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14),
            Margin = new Thickness(0),
            Child = body
        };
        AttachHoverMotion(card, 1.006f);
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        host.Children.Add(card);
    }

    private void AddWallpaperCard(
        Grid host,
        int row,
        int column,
        string title,
        string description,
        SpankyWallpaperTheme theme,
        SpankyWallpaperTheme? currentWallpaperTheme)
    {
        while (host.RowDefinitions.Count <= row)
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var previewImage = new Image
        {
            Name = "ThemeWallpaperPreview_" + theme,
            Height = 150,
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        // The source photos are 2048x1152, but their cards are only 150 px tall.
        // Decode a bounded preview after the page has loaded, rather than
        // constructing full-size image sources on the navigation hot path.
        // A fresh Loaded event retries correctly if navigation detached the
        // cached tree before the low-priority callback had a chance to run.
        previewImage.Loaded += (_, _) =>
        {
            if (previewImage.Source != null) return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_windowLifetimeCts.IsCancellationRequested ||
                    !previewImage.IsLoaded || previewImage.Source != null) return;
                BitmapImage? source = WallpaperPreviewSource(theme);
                if (source == null) return;
                previewImage.Source = source;
            });
        };

        var preview = new Border
        {
            Height = 150,
            CornerRadius = new CornerRadius(14),
            BorderBrush = GlassEdgeBrush(),
            BorderThickness = new Thickness(1),
            Child = previewImage
        };

        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(preview);
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        body.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        bool active = currentWallpaperTheme == theme;
        var button = QuickButton(active ? "Aktivní" : "Použít", async () =>
        {
            await Task.Run(() => WallpaperThemeService.Apply(theme));
            InvalidateThemesPageCache();
            await ShowMessageAsync("Personalizace", $"Pozadí {title} bylo použito.");
            await ShowSectionAsync("themes");
        });
        button.IsEnabled = !active;
        body.Children.Add(button);

        var card = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = active ? GlassBlueEdgeBrush() : SectionBorderBrush(),
            BorderThickness = new Thickness(active ? 1.5 : 1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14),
            Child = body
        };
        AttachHoverMotion(card, 1.006f);
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        host.Children.Add(card);
    }
}
