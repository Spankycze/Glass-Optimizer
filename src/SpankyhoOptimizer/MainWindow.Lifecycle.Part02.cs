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
        TimeSpan postTrimInterval = TimeSpan.FromMinutes(1);
        while (!token.IsCancellationRequested)
        {
            TimeSpan idleFor = DateTime.UtcNow - _lastNavigationUtc;
            TimeSpan wait = idleFor >= idleThreshold
                ? postTrimInterval
                : idleThreshold - idleFor;

            if (wait < TimeSpan.FromSeconds(1))
                wait = TimeSpan.FromSeconds(1);

            try
            {
                await System.Threading.Tasks.Task.Delay(wait, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break; // Expected normal shutdown, not an async error.
            }
            if (token.IsCancellationRequested) break;

            // Navigation may have happened while the delay was in flight. Re-check off the
            // UI thread and only enqueue work when the user has actually been idle long enough.
            if (DateTime.UtcNow - _lastNavigationUtc < idleThreshold)
                continue;

            if (!TryReserveIdleTrimDispatch())
                continue;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    try
                    {
                        if (!token.IsCancellationRequested && !_windowLifetimeCts.IsCancellationRequested)
                            RunIdleCacheTrimOnce();
                    }
                    finally
                    {
                        ReleaseIdleTrimDispatch();
                    }
                }))
                ReleaseIdleTrimDispatch();
        }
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
        var originalCache = _settingsPageCache;
        var originalCacheAt = _settingsPageCacheAt;
        var originalLastNavigationUtc = _lastNavigationUtc;
        try
        {
            int oldPending = System.Threading.Volatile.Read(ref _idleTrimDispatchPending);
            try
            {
                ReleaseIdleTrimDispatch();
                if (!TryReserveIdleTrimDispatch() || TryReserveIdleTrimDispatch())
                    throw new InvalidOperationException("Idle maintenance queued duplicate dispatch.");
                ReleaseIdleTrimDispatch();
                if (!TryReserveIdleTrimDispatch())
                    throw new InvalidOperationException("Idle maintenance reservation stuck after release.");
            }
            finally
            {
                System.Threading.Volatile.Write(ref _idleTrimDispatchPending, oldPending);
            }
            _settingsPageCache = new System.Collections.Generic.List<Microsoft.UI.Xaml.UIElement>
            {
                new Microsoft.UI.Xaml.Controls.Border()
            };
            _settingsPageCacheAt = DateTime.UtcNow;
            _lastNavigationUtc = DateTime.UtcNow - TimeSpan.FromMinutes(2);
            RunIdleCacheTrimOnce(allowMemoryPressureTrim: false);
            if (_settingsPageCache == null)
                throw new InvalidOperationException("Idle trim removed a non-expired settings cache.");

            _settingsPageCacheAt = DateTime.UtcNow - TimeSpan.FromMinutes(6);
            RunIdleCacheTrimOnce(allowMemoryPressureTrim: false);
            if (_settingsPageCache != null)
                throw new InvalidOperationException("Idle trim did not remove an expired settings cache.");

            // The background trim would change process memory during the smoke,
            // so only its gate is proven here, against fixed values.
            DateTime gateNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            long aboveFloor = 320L * 1024 * 1024;
            if (MemoryPressureService.BackgroundTrimAllowed(false, aboveFloor, gateNow, default))
                throw new InvalidOperationException("Working-set trim allowed while the window is in the foreground.");
            if (MemoryPressureService.BackgroundTrimAllowed(true, 160L * 1024 * 1024, gateNow, default))
                throw new InvalidOperationException("Working-set trim allowed below the working-set floor.");
            if (MemoryPressureService.BackgroundTrimAllowed(true, aboveFloor, gateNow, gateNow - TimeSpan.FromMinutes(1)))
                throw new InvalidOperationException("Working-set trim allowed inside the cooldown.");
            if (!MemoryPressureService.BackgroundTrimAllowed(true, aboveFloor, gateNow, gateNow - TimeSpan.FromMinutes(6)))
                throw new InvalidOperationException("Working-set trim blocked after the cooldown.");

            LogService.Info("IDLE_CACHE_TRIM_SMOKE_OK");
        }
        finally
        {
            _settingsPageCache = originalCache;
            _settingsPageCacheAt = originalCacheAt;
            _lastNavigationUtc = originalLastNavigationUtc;
        }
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
