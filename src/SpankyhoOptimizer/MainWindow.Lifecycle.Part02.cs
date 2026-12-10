using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async System.Threading.Tasks.Task RunIdleCacheTrimLoopAsync()
    {
        if (_windowLifetimeCts.IsCancellationRequested) return;
        if (_idleCacheTrimCts != null)
            await _idleCacheTrimCts.CancelAsync();
        _idleCacheTrimCts?.Dispose();
        _idleCacheTrimCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
        var token = _idleCacheTrimCts.Token;
        TimeSpan idleThreshold = TimeSpan.FromSeconds(90);
        await RunIdleCacheTrimLoopAsyncPhase(token, idleThreshold);
    }

    private void RunIdleCacheTrimOnce(bool allowMemoryPressureTrim = true)
    {
        if (DateTime.UtcNow - _lastNavigationUtc < TimeSpan.FromSeconds(90)) return;
        TrimExpiredUiPageCaches();
        // After 90s with no navigation, keep the active page and two warm
        // return targets. Release the other offscreen XAML trees instead of
        // retaining every section until its independent 3-5min TTL. This
        // reuses the existing idle worker; no new timer, forced GC or scan.
        if (Environment.WorkingSet >= 210L * 1024 * 1024)
            TrimInactiveHeavyPageCaches(_section, maxPages: 3, maxEvictions: 16);
        if (allowMemoryPressureTrim && MemoryPressureService.IsElevated())
        {
            MemoryPressureService.TrimHeavyCaches(pressureAlreadyConfirmed: true);
            TrimUiPageCachesForMemoryPressure();
        }
        // The cache release above keeps its resident pages, so this trim is what
        // actually lowers RAM. It has its own lower floor than IsElevated()
        // because the measured post-navigation plateau is below that pressure gate.
        if (allowMemoryPressureTrim)
            MemoryPressureService.TryTrimBackgroundWorkingSet(_windowHandle);
    }

    internal void RunIdleCacheTrimSmoke()
    {
        RunIdleCacheTrimSmokePhase();
    }

    private void TrimUiPageCachesForMemoryPressure()
    {
        InvalidateOverviewPageCache();
        InvalidateComponentsPageCache();
        InvalidateDefenderPageCache(includeStaticShell: true);
        InvalidateFixerPageCache();
        InvalidateGpuPageCache(includeStaticShell: true);
        InvalidateNetworkPageCache();
        InvalidatePowerPageCache();
        InvalidateThemesPageCache();
        InvalidateRestorePageCache();
        InvalidateStartupPageCache();
        InvalidateStoragePageCache(includeStaticShell: true);
        InvalidateUpdatePageCache();
        InvalidateSpicetifyPageCache();
        InvalidateAiPageCache();
        InvalidateDebloatPageCache();
        InvalidateSettingsPageCache();
        InvalidateSystemPageCache();
        InvalidatePrivacyPageCache();
        InvalidateUiPageCache();
        InvalidateMemoryRecommendedPanel();
        InvalidateContextMenuUiCache();
    }

    internal void RunBackingCacheTrimSmoke()
    {
        _debloatRowsCache = new SpankyhoOptimizer.ViewModels.DebloatRowViewModel[1];
        _debloatRowsSnapshot = Array.Empty<InstalledAppInfo>();
        _taskRowsCache = new SpankyhoOptimizer.ViewModels.TaskRowViewModel[1];
        _taskRowsSnapshot = Array.Empty<TaskInfo>();
        _gpuInstalledText = new Microsoft.UI.Xaml.Controls.TextBlock();
        _gpuOfficialText = new Microsoft.UI.Xaml.Controls.TextBlock();
        _gpuCommunityText = new Microsoft.UI.Xaml.Controls.TextBlock();
        _gpuDriverStatus = new Microsoft.UI.Xaml.Controls.TextBlock();
        _gpuUpdateBadge = new Microsoft.UI.Xaml.Controls.TextBlock();
        _gpuToolsCard = new Microsoft.UI.Xaml.Controls.Border();
        _storageToolsCard = new Microsoft.UI.Xaml.Controls.Border();
        _startupVirtualList = new Microsoft.UI.Xaml.Controls.ListView();
        _driverRows = new[] { TweakVirtualRowViewModel.Header("DRIVER") };
        _driverVirtualList = new Microsoft.UI.Xaml.Controls.ListView();
        _componentsContextCard = new Microsoft.UI.Xaml.Controls.Border();
        _memoryRecommendedPanel = new Microsoft.UI.Xaml.Controls.Border();
        _networkAdvancedBody = new Microsoft.UI.Xaml.Controls.StackPanel();

        // Simulate an abandoned deferred virtual batch holding an old visual tree.
        // ClearVirtualTweakRows must release both target Panel and row VM references.
        var deferred = _deferredVirtualStates["system"];
        deferred.RowTemplate = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate");
        deferred.Groups.Enqueue(new DeferredVirtualGroup(
            new Microsoft.UI.Xaml.Controls.StackPanel(),
            "SMOKE",
            new System.Collections.Generic.List<TweakVirtualRowViewModel> { TweakVirtualRowViewModel.Header("SMOKE") }));
        deferred.BatchQueued = true;
        ClearVirtualTweakRows();
        if (deferred.Groups.Count != 0 || deferred.RowTemplate != null || deferred.BatchQueued)
            throw new InvalidOperationException("Deferred virtual UI references survived ClearVirtualTweakRows.");

        InvalidateDebloatPageCache();
        InvalidateComponentsPageCache();
        InvalidateGpuPageCache(includeStaticShell: true);
        InvalidateStoragePageCache(includeStaticShell: true);
        InvalidateNetworkPageCache();
        InvalidateStartupPageCache();
        InvalidateMemoryRecommendedPanel();
        if (_debloatRowsCache != null || _debloatRowsSnapshot != null || _taskRowsCache != null || _taskRowsSnapshot != null ||
            _gpuInstalledText != null || _gpuOfficialText != null || _gpuCommunityText != null || _gpuDriverStatus != null ||
            _gpuUpdateBadge != null || _gpuToolsCard != null || _gpuStatsShell != null ||
            _gpuNameTile != null || _gpuDriverTile != null || _gpuDriverCenterTile != null || _storageToolsCard != null ||
            _storageStaticHero != null || _storageStaticMetrics != null || _startupVirtualList != null ||
            _driverRows != null || _driverVirtualList != null ||
            _componentsContextCard != null || _memoryRecommendedPanel != null || _networkAdvancedBody != null)
            throw new InvalidOperationException("Backing UI/cache trim failed.");
        LogService.Info("BACKING_CACHE_TRIM_SMOKE_OK");
    }

    private void CleanupWindowResources()
    {
        StopRoundedGlassResizeTimer();
        StopTopUpdaterScramble();
        if (_topUpdaterFillStoryboard != null)
        {
            _topUpdaterFillStoryboard.Stop();
            _topUpdaterFillStoryboard = null;
        }
        _topUpdaterMatrixBitmap = null;
        _sidebarLiquidLens = null;
        if (_pageScrollSettleTimer != null)
        {
            _pageScrollSettleTimer.Stop();
            if (_pageScrollSettleTimerTickHandler != null)
                _pageScrollSettleTimer.Tick -= _pageScrollSettleTimerTickHandler;
            _pageScrollSettleTimer = null;
            _pageScrollSettleTimerTickHandler = null;
            _lastPageScrollResizeTicks = 0;
        }
        if (!_windowLifetimeCts.IsCancellationRequested)
            _windowLifetimeCts.Cancel();

        _liveMetricsCts?.Cancel();
        _liveMetricsCts?.Dispose();
        _liveMetricsCts = null;
        GpuPdhUsageService.Dispose();
        DiskPdhUsageService.Dispose();
        AiSystemSmoothnessGuardService.StopSampling();
        HardwareChangeMonitorService.Stop();
        _idleCacheTrimCts?.Cancel();
        _idleCacheTrimCts?.Dispose();
        _idleCacheTrimCts = null;
        _upstreamUpdateCts?.Cancel();
        _upstreamUpdateCts?.Dispose();
        _upstreamUpdateCts = null;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        foreach (var tweak in _tweakCache.Values.SelectMany(x => x).Distinct())
            tweak.PropertyChanged -= Tweak_PropertyChanged;
        _tweakCache.Clear();
        _subSelectorCache.Clear();
        InvalidateOverviewPageCache(forceRelease: true);
        TrimUiPageCachesForMemoryPressure();
    }
}
