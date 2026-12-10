using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task RunReleaseUiSmokePhaseAsync(MainWindow releaseUiMw)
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
}

