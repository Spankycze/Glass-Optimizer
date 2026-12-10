using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Dispatching;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(UIElement FirstRoot, CancellationToken FirstDeadlineToken, ImageSource? FirstNeonSource, ImageSource? FirstPurpleSource)> RunThemesCacheReadinessPhaseAsync()
    {
        InvalidateThemesPageCache();
        await ShowSectionAsync("themes");
        // Both deferred cards and both bounded previews must be visible and
        // decoded before testing cache reuse, not merely present in source.
        bool wallpaperPreviewsReady = false;
        for (int attempt = 0; attempt < 35; attempt++)
        {
            Grid? cards = FindThemeGrid(ContentStack, "ThemeWallpaperCards");
            Grid? hub = FindThemeGrid(ContentStack, "ThemeHubCards");
            if (cards != null && cards.Children.Count == 2 && hub?.Children.Count == 4 && ThemesWallpaperPreviewsReady(cards))
            {
                wallpaperPreviewsReady = true;
                break;
            }
            await Task.Delay(25);
        }
        if (!wallpaperPreviewsReady)
            throw new InvalidOperationException("Deferred Themes hub or wallpaper cards/previews did not materialize.");
        ImageSource? firstNeonSource = FindThemeImage(ContentStack, "ThemeWallpaperPreview_NeonWave")?.Source;
        ImageSource? firstPurpleSource = FindThemeImage(ContentStack, "ThemeWallpaperPreview_PurpleValley")?.Source;
        if (firstNeonSource == null || firstPurpleSource == null)
            throw new InvalidOperationException("Themes wallpaper preview sources were not decoded.");
        if (_themesPageCache is not { Count: > 0 })
            throw new InvalidOperationException("Themes page was not captured.");
        var firstRoot = _themesPageCache[0];
        CancellationToken firstDeadlineToken = _themesCacheExpiryCts?.Token ??
            throw new InvalidOperationException("Themes deadline not scheduled for newly cached page.");
        return (firstRoot, firstDeadlineToken, firstNeonSource, firstPurpleSource);
    }

    private async Task RunThemesCacheReusePhaseAsync(UIElement firstRoot)
    {
        await ShowSectionAsync("settings");
        await ShowSectionAsync("themes");
        if (_themesPageCache is not { Count: > 0 } ||
            !ReferenceEquals(_themesPageCache[0], firstRoot) ||
            !ReferenceEquals(ContentStack.Children[0], firstRoot))
            throw new InvalidOperationException("Themes page cache failed to reuse the visual tree.");

        // Repeated clicks on the already active Themes page must not rebuild
        // WinUI wrappers or advance the navigation generation while TTL is fresh.
        int sameSectionGeneration = _navigationGeneration;
        for (int i = 0; i < 10; i++)
            await ShowSectionAsync("themes");
        if (_navigationGeneration != sameSectionGeneration ||
            !ReferenceEquals(ContentStack.Children[0], firstRoot))
            throw new InvalidOperationException("Themes same-section fast path rebuilt the visual tree.");
    }
}

