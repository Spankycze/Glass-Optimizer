using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private FrameworkElement BuildInstalledAppRowPhase(InstalledAppInfo app, CheckBox check)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(check);
        var iconBox = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(10), Background = AccentSoftBrush() };
        if (!string.IsNullOrWhiteSpace(app.LogoPath) && File.Exists(app.LogoPath))
        {
            try { var img = new Image { Width = 28, Height = 28 }; img.Source = new BitmapImage(new Uri(app.LogoPath)) { DecodePixelWidth = 28 }; iconBox.Child = img; }
            catch { iconBox.Child = new FontIcon { Glyph = "\uE71D", Foreground = AccentBrush() }; }
        }
        else
        {
            iconBox.Child = new FontIcon { Glyph = "\uE71D", Foreground = AccentBrush() };
            bool logoRequested = false;
            iconBox.Loaded += (_, _) =>
            {
                if (logoRequested) return;
                logoRequested = true;
                SafeTaskService.Forget(
                    LoadInstalledAppLogoAsync(), "debloat", "Lazy installed app logo");
            };
            async Task LoadInstalledAppLogoAsync()
            {
                try
                {
                    string? lazy = await InstalledAppService.GetLogoPathAsync(app.PackageFullName);
                    if (!string.IsNullOrWhiteSpace(lazy) && File.Exists(lazy))
                    {
                        var img = new Image { Width = 28, Height = 28, Source = new BitmapImage(new Uri(lazy)) { DecodePixelWidth = 28 } };
                        iconBox.Child = img;
                    }
                }
                catch { }
            }
        }
        Grid.SetColumn(iconBox, 1); grid.Children.Add(iconBox);
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        title.Children.Add(new TextBlock { Text = app.DisplayName, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap });
        if (app.Recommended) title.Children.Add(Badge("Doporučené", "SpankySuccessBrush"));
        if (app.Protected) title.Children.Add(Badge("Chráněné", "SpankyWarningBrush"));
        else if (app.Risk == DebloatRisk.Advanced) title.Children.Add(Badge("Pokročilé", "SpankyWarningBrush"));
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = $"{app.CategoryLabel} • {app.RiskLabel} • {app.Publisher}", FontSize = 11.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = app.Reason, FontSize = 11, Foreground = TextSecondaryBrush(), Opacity = .82, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 2); grid.Children.Add(text);
        var row = new Border { Background = SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = new Thickness(0, 0, 0, _darkTheme ? 1.1 : 1), CornerRadius = new CornerRadius(0), Padding = new Thickness(10, 8, 10, 8), Child = grid }; AttachHoverMotion(row, 1.004f); return row;
    }
}

