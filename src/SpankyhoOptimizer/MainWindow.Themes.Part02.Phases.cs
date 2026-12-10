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

    private void AddWallpaperCardPhase(Grid host, int row, int column, string title, string description, SpankyWallpaperTheme theme, SpankyWallpaperTheme? currentWallpaperTheme, Border preview)
    {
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
