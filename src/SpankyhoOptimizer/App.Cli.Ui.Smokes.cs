using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunPowershellCenterSmokeAsync(string[] cli, long windowActivatedMs, MainWindow powerShellCenterMw)
    {
            try
            {
                await powerShellCenterMw.RunPowerShellCenterSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("POWERSHELL_CENTER_SMOKE_FAIL", ex);
                Environment.Exit(74);
            }
            return true;
    }

    private async Task<bool> RunLiveMetricsLifecycleSmokeAsync(string[] cli, long windowActivatedMs, MainWindow liveMetricsMw)
    {
            try { await liveMetricsMw.RunLiveMetricsLifecycleSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("LIVE_METRICS_LIFECYCLE_SMOKE_FAIL", ex); Environment.Exit(73); }
            return true;
    }

    private async Task<bool> RunOverviewStatusSmokeAsync(string[] cli, long windowActivatedMs, MainWindow overviewStatusMw)
    {
            try { await Task.Delay(500); await overviewStatusMw.RunOverviewStatusSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("OVERVIEW_STATUS_SMOKE_FAIL", ex); Environment.Exit(75); }
            return true;
    }

    private async Task<bool> RunActivityUiSmokeAsync(string[] cli, long windowActivatedMs, MainWindow activityUiMw)
    {
            try
            {
                await Task.Delay(500);
                await activityUiMw.RunActivityUiPopulationSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("activity", "ACTIVITY_UI_POPULATION_SMOKE_FAIL", ex);
                Environment.Exit(105);
            }
            return true;
    }

    private async Task<bool> RunNavigationCacheSmokeAsync(string[] cli, long windowActivatedMs, MainWindow navigationMw)
    {
            try
            {
                await Task.Delay(500);
                for (int i = 0; i < 12; i++) await navigationMw.RunOverviewCacheSmokeAsync();
                LogService.Info("NAVIGATION_CACHE_REPEAT_SMOKE_OK samples=12");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("NAVIGATION_CACHE_REPEAT_SMOKE_FAIL", ex); Environment.Exit(73); }
            return true;
    }

    private async Task<bool> RunSystemPinnedHostSmokeAsync(string[] cli, long windowActivatedMs, MainWindow pinnedSystemMw)
    {
            try
            {
                await Task.Delay(500);
                await pinnedSystemMw.RunSystemDeferredRenderSmokeAsync();
                LogService.Info("performance", "SYSTEM_PINNED_HOST_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("performance", "SYSTEM_PINNED_HOST_SMOKE_FAIL", ex);
                Environment.Exit(76);
            }
            return true;
    }

    private async Task<bool> RunStorageAdvisorLazySmokeAsync(string[] cli, long windowActivatedMs, MainWindow lazyStorageMw)
    {
            try
            {
                await lazyStorageMw.RunStorageAdvisorLazySmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("storage", "STORAGE_ADVISOR_LAZY_SMOKE_FAIL", ex);
                Environment.Exit(93);
            }
            return true;
    }

    private async Task<bool> RunContextMenuLazySmokeAsync(string[] cli, long windowActivatedMs, MainWindow lazyContextMenuMw)
    {
            try
            {
                await lazyContextMenuMw.RunContextMenuLazyRenderSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("ui", "CONTEXT_MENU_LAZY_RENDER_SMOKE_FAIL", ex);
                Environment.Exit(92);
            }
            return true;
    }

    private async Task<bool> RunReleaseUiSmokeAsync(string[] cli, long windowActivatedMs, MainWindow releaseUiMw)
    {
            try
            {
                int completedUiGates = 0;
                async Task RunGateAsync(string gate, Func<Task> action)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    await action();
                    completedUiGates++;
                    LogService.Info("release-ui-smoke", $"{gate}_OK ms={sw.ElapsedMilliseconds}");
                }

                // Allow the startup XAML work to settle before measuring cache navigation.
                await Task.Delay(500);
                await RunGateAsync("DRIVERS_UI_SMOKE", releaseUiMw.RunDriversUiSmokeAsync);
                await RunGateAsync("TASK_SCHEDULER_UI_SMOKE", releaseUiMw.RunTaskSchedulerUiSmokeAsync);
                await RunGateAsync("STARTUP_RENDER_SMOKE", releaseUiMw.RunStartupRenderSmokeAsync);
                await RunGateAsync("ACTIVITY_SNAPSHOT_SMOKE", ActivityProcessSnapshotService.RunCacheSmokeAsync);
                await RunGateAsync("ACTIVITY_UI_POPULATION_SMOKE", releaseUiMw.RunActivityUiPopulationSmokeAsync);
                await RunGateAsync("POWER_RENDER_SMOKE", releaseUiMw.RunPowerRenderSmokeAsync);
                await RunGateAsync("NAV_TAIL_SMOKE", releaseUiMw.RunNavigationTailLatencySmokeAsync);
                await RunGateAsync("NAV_HOST_REUSE_SMOKE", releaseUiMw.RunNavigationHostReuseSmokeAsync);
                await RunGateAsync("FIXER_HERO_LIFECYCLE_SMOKE", releaseUiMw.RunFixerDeferredHeroSmokeAsync);
                await RunGateAsync("NAV_DETACHED_DEADLINE_SMOKE", releaseUiMw.RunDetachedHostCleanupUnderNavigationSmokeAsync);
                await RunGateAsync("AI_PROGRESS_UI_SMOKE", () => releaseUiMw.RunAiProgressUiSmokeAsync());
                await RunGateAsync("AI_RUNTIME_PAGE_CACHE_SMOKE", releaseUiMw.RunAiRuntimePageCacheSmokeAsync);
                await RunGateAsync("NIC_UI_SMOKE", releaseUiMw.RunNicUiSmokeAsync);
                await RunGateAsync("GPU_DEFERRED_RENDER_SMOKE", releaseUiMw.RunGpuDeferredRenderSmokeAsync);
                await RunGateAsync("USB_DEFERRED_RENDER_SMOKE", releaseUiMw.RunUsbDeferredRenderSmokeAsync);
                await RunGateAsync("DEFENDER_DEFERRED_ACTIONS_SMOKE", releaseUiMw.RunDefenderDeferredActionsSmokeAsync);
                await RunGateAsync("COMMUNITY_CURSOR_POPUP_SMOKE", () =>
                {
                    LogService.Info("release-ui-smoke", releaseUiMw.RunCommunityCursorPopupLifecycleSmoke());
                    return Task.CompletedTask;
                });
                await RunGateAsync("COMMUNITY_CURSOR_LAYOUT_SMOKE", releaseUiMw.RunCommunityCursorLayoutSmokeAsync);
                await RunGateAsync("CURSOR_WATCHDOG_SMOKE", () =>
                {
                    LogService.Info("release-ui-smoke", CursorThemeService.RunWatchdogNonMutatingSmoke());
                    return Task.CompletedTask;
                });
                await RunGateAsync("STORAGE_TOOLS_CACHE_SMOKE", releaseUiMw.RunStorageToolsCacheSmokeAsync);
                await RunGateAsync("OVERVIEW_CACHE_SMOKE", releaseUiMw.RunOverviewCacheSmokeAsync);
                await RunGateAsync("OVERVIEW_STATUS_SMOKE", releaseUiMw.RunOverviewStatusSmokeAsync);
                await RunGateAsync("OVERVIEW_GAUGE_HOTPATH_SMOKE", () => releaseUiMw.RunOverviewGaugeHotpathSmokeAsync());
                await RunGateAsync("LIVE_METRICS_LIFECYCLE_SMOKE", releaseUiMw.RunLiveMetricsLifecycleSmokeAsync);
                await RunGateAsync("OVERVIEW_ACTIVE_TWEAK_MERGE_SMOKE", () =>
                {
                    LogService.Info("release-ui-smoke", MainWindow.RunOverviewActiveTweakMergeSmoke());
                    return Task.CompletedTask;
                });
                await RunGateAsync("GPU_DEFERRED_TWEAK_SMOKE", releaseUiMw.RunGpuDeferredTweakSmokeAsync);
                await RunGateAsync("GPU_STALE_CACHE_REUSE_SMOKE", releaseUiMw.RunGpuStaleCacheNavigationSmokeAsync);
                await RunGateAsync("STORAGE_STALE_CACHE_REUSE_SMOKE", releaseUiMw.RunStorageStaleCacheNavigationSmokeAsync);
                await RunGateAsync("PROGRESS_PREDICATE_SMOKE", releaseUiMw.RunProgressPredicateSmokeAsync);
                await RunGateAsync("POWERSHELL_CENTER_SMOKE", releaseUiMw.RunPowerShellCenterSmokeAsync);
                // Real WinUI Invoke on the production reset button factory, but
                // with an isolated in-memory setting; never touch user motion.txt.
                await RunGateAsync("GLASS_MOTION_RESET_UI_SMOKE", releaseUiMw.RunGlassMotionResetUiSmokeAsync);
                // Theme render runs last because it intentionally rebuilds shell/page caches.
                await RunGateAsync("THEME_RENDER_SMOKE", releaseUiMw.RunThemeRenderSmokeAsync);
                LogService.Info("release-ui-smoke", $"RELEASE_UI_SMOKE_BUNDLE_OK count={completedUiGates}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("release-ui-smoke", "RELEASE_UI_SMOKE_BUNDLE_FAIL", ex);
                Environment.Exit(73);
            }
            return true;
    }

    private async Task<bool> RunProgressLifecycleSmokeAsync(string[] cli, long windowActivatedMs, MainWindow progressLifecycleMw)
    {
            try
            {
                await progressLifecycleMw.RunProgressPredicateSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "PROGRESS_LIFECYCLE_SMOKE_FAIL", ex);
                Environment.Exit(74);
            }
            return true;
    }

    private async Task<bool> RunSystemColdRenderSmokeAsync(string[] cli, long windowActivatedMs, MainWindow systemColdMw)
    {
            try { await systemColdMw.RunSystemColdRenderSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("SYSTEM_COLD_RENDER_SMOKE_FAIL", ex); Environment.Exit(57); }
            return true;
    }

    private async Task<bool> RunVirtualResourcePrewarmSmokeAsync(string[] cli, long windowActivatedMs, MainWindow virtualPrewarmMw)
    {
            try { await virtualPrewarmMw.RunVirtualResourcePrewarmSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("VIRTUAL_RESOURCE_PREWARM_SMOKE_FAIL", ex); Environment.Exit(55); }
            return true;
    }

    private async Task<bool> RunResourceCacheSmokeBundleAsync(string[] cli, long windowActivatedMs, MainWindow resourceCacheMw)
    {
            try
            {
                var bundleSw = System.Diagnostics.Stopwatch.StartNew();
                await resourceCacheMw.RunVirtualResourcePrewarmSmokeAsync().WaitAsync(TimeSpan.FromSeconds(30));
                LogService.Info("resource-cache-smoke", $"VIRTUAL_RESOURCE_PREWARM_SMOKE_OK ms={bundleSw.ElapsedMilliseconds}");
                bundleSw.Restart();
                await RunDebloatCacheSmokeCoreAsync().WaitAsync(TimeSpan.FromSeconds(120));
                LogService.Info("resource-cache-smoke", $"DEBLOAT_CACHE_SMOKE_OK ms={bundleSw.ElapsedMilliseconds}");
                LogService.Info("resource-cache-smoke", "RESOURCE_CACHE_SMOKE_BUNDLE_OK count=2");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("resource-cache-smoke", "RESOURCE_CACHE_SMOKE_BUNDLE_FAIL", ex);
                Environment.Exit(76);
            }
            return true;
    }

    private async Task<bool> RunThemeRenderSmokeAsync(string[] cli, long windowActivatedMs, MainWindow themeMw)
    {
            try { await themeMw.RunThemeRenderSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("THEME_RENDER_SMOKE_FAIL", ex); Environment.Exit(54); }
            return true;
    }

    private async Task<bool> RunVisualLayoutSmokeAsync(string[] cli, long windowActivatedMs, MainWindow visualMw)
    {
            try { await visualMw.RunVisualLayoutSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("VISUAL_LAYOUT_SMOKE_FAIL", ex); Environment.Exit(77); }
            return true;
    }

    private async Task<bool> RunCommunityCursorLayoutSmokeAsync(string[] cli, long windowActivatedMs, MainWindow cursorLayoutMw)
    {
            try { await cursorLayoutMw.RunCommunityCursorLayoutSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("COMMUNITY_CURSOR_LAYOUT_SMOKE_FAIL", ex); Environment.Exit(78); }
            return true;
    }

    private async Task<bool> RunVisualCaptureSmokeAsync(string[] cli, long windowActivatedMs, MainWindow captureMw)
    {
            try { await captureMw.RunVisualCaptureSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("VISUAL_CAPTURE_SMOKE_FAIL", ex); Environment.Exit(78); }
            return true;
    }
}

