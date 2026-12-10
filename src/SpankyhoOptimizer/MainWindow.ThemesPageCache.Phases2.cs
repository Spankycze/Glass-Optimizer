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

    internal async System.Threading.Tasks.Task RunThemesPageCacheSmokeAsyncPhase(System.Threading.CancellationToken firstDeadlineToken)
    {
        if (!firstDeadlineToken.IsCancellationRequested)
            throw new InvalidOperationException("Rebuilding Themes failed to cancel its previous deadline.");

        // A queued expiry from the earlier tree must not invalidate this new one.
        int activeEpoch = _themesPageCacheEpoch;
        ExpireThemesCacheForEpoch(activeEpoch - 1);
        if (_themesPageCache is not { Count: > 0 } ||
            _themesCacheExpiryCts is null ||
            _themesCacheExpiryCts.IsCancellationRequested)
            throw new InvalidOperationException("Older Themes expiry removed or canceled a newer cached tree.");

        // No new navigation: the timeout must still relinquish its WinUI references.
        // Exercise the exact async Task.Delay + Low-priority DispatcherQueue expiry
        // path using a bounded smoke deadline instead of sleeping 8 wall-clock seconds.
        TimeSpan smokeDeadline = TimeSpan.FromMilliseconds(250);
        _themesPageCacheTtlOverride = smokeDeadline;
        try
        {
            CaptureThemesPageCache();
            await ShowSectionAsync("settings");
            await Task.Delay(smokeDeadline);
            for (int i = 0; i < 20 && _themesPageCache != null; i++)
                await Task.Delay(50);
            if (_themesPageCache != null || _themesCacheExpiryCts != null)
                throw new InvalidOperationException("Inactive Themes cache retained its tree or expiry token after deadline.");
        }
        finally
        {
            _themesPageCacheTtlOverride = null;
        }

        InvalidateThemesPageCache();
        LogService.Info("theme", $"THEMES_PAGE_CACHE_SMOKE_OK hubCards=4 previews=2 decodeWidth={WallpaperPreviewDecodeWidth}");
    }
}
