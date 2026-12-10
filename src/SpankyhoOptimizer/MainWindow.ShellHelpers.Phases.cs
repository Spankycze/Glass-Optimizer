using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static FrameworkElement SectionIconPhase(string tag, double size)
    {
        string name = SectionIconName(tag);
        var fallback = new FontIcon
        {
            Glyph = FallbackGlyph(tag),
            FontFamily = SharedFallbackIconFont,
            FontSize = Math.Max(14, size * 0.72),
            Width = size,
            Height = size,
            Foreground = TextSecondaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.82
        };

        var image = new Image
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        void AssignFreshSource()
        {
            image.Source = SectionIconSource(tag);
        }

        image.ImageOpened += (_, _) =>
        {
            fallback.Visibility = Visibility.Collapsed;
        };
        image.ImageFailed += (_, e) =>
        {
            fallback.Visibility = Visibility.Visible;
            image.Visibility = Visibility.Collapsed;
            LogService.Error("ui", $"ICON_LOAD_FAILED tag={tag} asset={name}.svg error={e.ErrorMessage}");
        };
        image.Loaded += (_, _) =>
        {
            if (image.Source == null)
            {
                image.Visibility = Visibility.Visible;
                AssignFreshSource();
            }
        };

        AssignFreshSource();

        var host = new Grid
        {
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        host.Children.Add(fallback);
        host.Children.Add(image);
        return host;
    }
}

