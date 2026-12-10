using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private readonly System.Threading.CancellationTokenSource _windowLifetimeCts = new();
    private DateTime _lastNavigationCacheSweepUtc = DateTime.UtcNow;
    private DateTime _lastNavigationPressureCheckUtc = DateTime.UtcNow;
    // The timer runs off-thread; coalesce pending low-priority UI work instead
    // of stacking stale cache sweeps when composition is busy.
    private int _idleTrimDispatchPending;
    private bool TryReserveIdleTrimDispatch() =>
        System.Threading.Interlocked.CompareExchange(ref _idleTrimDispatchPending, 1, 0) == 0;
    private void ReleaseIdleTrimDispatch() =>
        System.Threading.Volatile.Write(ref _idleTrimDispatchPending, 0);

    private void CleanupForNavigation(string nextSection)
    {
        bool sectionChanged = !string.Equals(_section, nextSection, StringComparison.OrdinalIgnoreCase);
        if (!sectionChanged) return;

        if (UseVirtualTweakRows())
            ClearVirtualTweakRows();
        if (_section == "debloat")
            InstalledAppService.TrimHeavyCache();
        if (_section == "overview" && _overviewPageCache == null)
            ReleaseOverviewGaugeVisuals();

        DateTime now = DateTime.UtcNow;

        // Expiry checks can invalidate several visual trees at once. The idle loop
        // already performs the authoritative one-minute sweep, so keep this only as
        // a sparse safety net during sustained active navigation.
        if (now - _lastNavigationCacheSweepUtc >= TimeSpan.FromSeconds(60))
        {
            _lastNavigationCacheSweepUtc = now;
            TrimExpiredUiPageCaches();
        }

        // Memory pressure is already checked by the idle maintenance loop. Keep
        // normal section clicks free of GC/system-memory probing; only sample here
        // occasionally so sustained active navigation still has a pressure safety net.
        if (now - _lastNavigationPressureCheckUtc >= TimeSpan.FromSeconds(60))
        {
            _lastNavigationPressureCheckUtc = now;
            if (Environment.WorkingSet >= 320L * 1024 * 1024 && MemoryPressureService.IsElevated())
            {
                MemoryPressureService.TrimHeavyCaches(pressureAlreadyConfirmed: true);
                TrimUiPageCachesForMemoryPressure();
            }
        }

        // Separate from OS-wide low-memory mode: WinUI can retain many whole
        // XAML page trees during rapid navigation even when the machine has
        // free RAM. Bound only the off-screen heavyweight caches when this
        // process itself has grown, without GC forcing or touching settings.
        if (Environment.WorkingSet >= UiPageCacheBudgetPolicy.PressureWorkingSetBytes)
            TrimInactiveHeavyPageCaches(nextSection);
    }

    private void TrimInactiveHeavyPageCaches(string targetSection,
        int maxPages = UiPageCacheBudgetPolicy.MaxHeavyPages,
        int maxEvictions = UiPageCacheBudgetPolicy.MaxEvictionsPerNavigation)
    {
        TrimInactiveHeavyPageCachesPhase(targetSection, maxPages, maxEvictions);
    }

    private void TrimExpiredUiPageCaches()
    {
        DateTime now = DateTime.UtcNow;
        if (_overviewPageCache != null && now - _overviewPageCacheUsedAt > TimeSpan.FromMinutes(3)) InvalidateOverviewPageCache();
        if (_powerPageCache != null && now - _powerPageCacheAt > PowerPageCacheTtl) InvalidatePowerPageCache();
        if (_themesPageCache != null && now - _themesPageCacheAtUtc > ThemesPageCacheTtl) InvalidateThemesPageCache();
        if (_restorePageCache != null && now - _restorePageCacheUsedAt > TimeSpan.FromMinutes(5)) InvalidateRestorePageCache();
        if (_startupPageCache != null && now - _startupPageCacheAt > TimeSpan.FromSeconds(20)) InvalidateStartupPageCache();
        if (_defenderPageCache != null && now - _defenderPageCacheAt > TimeSpan.FromSeconds(20)) InvalidateDefenderPageCache();
        if (_debloatPageCache != null && now - _debloatPageCacheAt > TimeSpan.FromSeconds(60)) InvalidateDebloatPageCache();
        if (_fixerPageCache != null && now - _fixerDynamicAt > TimeSpan.FromMinutes(5)) InvalidateFixerPageCache();
        if (_aiPageCache != null && now - _aiPageCacheAt > TimeSpan.FromSeconds(60)) InvalidateAiPageCache();
        if (_settingsPageCache != null && now - _settingsPageCacheAt > TimeSpan.FromMinutes(5)) InvalidateSettingsPageCache();
        if (_networkPageCache != null && now - _networkPageCacheUsedAt > TimeSpan.FromSeconds(60)) InvalidateNetworkPageCache();
        if (_storagePageCache != null && now - _storagePageCacheUsedAt > TimeSpan.FromSeconds(60)) InvalidateStoragePageCache();
        if (_gpuPageCache != null && now - _gpuPageCacheUsedAt > TimeSpan.FromSeconds(60)) InvalidateGpuPageCache();
        if (_lianLiPageCache != null && now - _lianLiPageCacheUsedAt > LianLiPageCacheTtl) InvalidateLianLiPageCache();
        if (_updatePageCache != null && now - _updatePageCacheUsedAt > TimeSpan.FromSeconds(60)) InvalidateUpdatePageCache();
        if (_spicetifyPageCache != null && now - _spicetifyPageCacheAt > SpicetifyPageCacheTtl) InvalidateSpicetifyPageCache();
        if (_systemPageCache != null && now - _systemPageCacheUsedAt > TimeSpan.FromMinutes(5)) InvalidateSystemPageCache();
        if (_privacyPageCache != null && now - _privacyPageCacheUsedAt > TimeSpan.FromMinutes(3)) InvalidatePrivacyPageCache();
        if (_uiPageCache != null && now - _uiPageCacheUsedAt > TimeSpan.FromMinutes(3)) InvalidateUiPageCache();
        if (_contextMenuUiCache != null && now - _contextMenuUiCacheAt > TimeSpan.FromSeconds(60)) InvalidateContextMenuUiCache();

        List<string>? expiredComponents = null;
        foreach (var pair in _componentsPageCacheAt)
        {
            if (now - pair.Value <= TimeSpan.FromSeconds(20)) continue;
            (expiredComponents ??= new List<string>()).Add(pair.Key);
        }
        if (expiredComponents != null)
        {
            foreach (string sub in expiredComponents)
                InvalidateComponentsPageCache(sub);
        }
    }


}
