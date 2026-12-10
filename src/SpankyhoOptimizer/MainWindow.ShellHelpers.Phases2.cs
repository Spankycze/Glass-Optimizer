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

    private static FrameworkElement SidebarIconPhase(string section, double size, bool navigation = false)
    {
        string name = SidebarIconName(section);
        var fallback = new FontIcon
        {
            Glyph = FallbackGlyph(section),
            FontFamily = SharedFallbackIconFont,
            FontSize = Math.Max(16, size * 0.82),
            Width = 32,
            Height = 32,
            Foreground = SidebarIconAccent(section),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.95
        };

        var image = new Image
        {
            Width = navigation ? 28 : Math.Max(size, 29),
            Height = navigation ? 28 : Math.Max(size, 29),
            Opacity = 1,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        void AssignFreshSource()
        {
            image.Source = SidebarIconSource(name);
        }

        image.ImageOpened += (_, _) => fallback.Visibility = Visibility.Collapsed;
        image.ImageFailed += (_, e) =>
        {
            fallback.Visibility = Visibility.Visible;
            image.Visibility = Visibility.Collapsed;
            LogService.Error("ui", $"SIDEBAR_ICON_LOAD_FAILED section={section} asset={name}.svg error={e.ErrorMessage}");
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
            Width = navigation ? 30 : 36,
            Height = navigation ? 30 : 36,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        host.Children.Add(fallback);
        host.Children.Add(image);
        return host;
    }
}

