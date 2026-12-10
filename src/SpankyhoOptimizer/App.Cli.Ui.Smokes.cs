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
                await RunReleaseUiSmokePhaseAsync(releaseUiMw);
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

