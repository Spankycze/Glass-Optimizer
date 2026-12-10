using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchUiAsync(string[] cli, long windowActivatedMs)
    {
        if (HasArg(cli, "--powershell-center-smoke") && _window is MainWindow powerShellCenterMw)
            return await RunPowershellCenterSmokeAsync(cli, windowActivatedMs, powerShellCenterMw);

        if (HasArg(cli, "--live-metrics-lifecycle-smoke") && _window is MainWindow liveMetricsMw)
            return await RunLiveMetricsLifecycleSmokeAsync(cli, windowActivatedMs, liveMetricsMw);
        if (HasArg(cli, "--overview-status-smoke") && _window is MainWindow overviewStatusMw)
            return await RunOverviewStatusSmokeAsync(cli, windowActivatedMs, overviewStatusMw);
        if (HasArg(cli, "--activity-ui-smoke") && _window is MainWindow activityUiMw)
            return await RunActivityUiSmokeAsync(cli, windowActivatedMs, activityUiMw);
        if (HasArg(cli, "--navigation-cache-smoke") && _window is MainWindow navigationMw)
            return await RunNavigationCacheSmokeAsync(cli, windowActivatedMs, navigationMw);
        if (HasArg(cli, "--system-pinned-host-smoke") && _window is MainWindow pinnedSystemMw)
            return await RunSystemPinnedHostSmokeAsync(cli, windowActivatedMs, pinnedSystemMw);
        if (HasArg(cli, "--storage-advisor-lazy-smoke") && _window is MainWindow lazyStorageMw)
            return await RunStorageAdvisorLazySmokeAsync(cli, windowActivatedMs, lazyStorageMw);
        if (HasArg(cli, "--context-menu-lazy-smoke") && _window is MainWindow lazyContextMenuMw)
            return await RunContextMenuLazySmokeAsync(cli, windowActivatedMs, lazyContextMenuMw);
        if (HasArg(cli, "--release-ui-smoke") && _window is MainWindow releaseUiMw)
            return await RunReleaseUiSmokeAsync(cli, windowActivatedMs, releaseUiMw);

        if (HasArg(cli, "--progress-lifecycle-smoke") && _window is MainWindow progressLifecycleMw)
            return await RunProgressLifecycleSmokeAsync(cli, windowActivatedMs, progressLifecycleMw);

        if (HasArg(cli, "--system-cold-render-smoke") && _window is MainWindow systemColdMw)
            return await RunSystemColdRenderSmokeAsync(cli, windowActivatedMs, systemColdMw);

        if (HasArg(cli, "--virtual-resource-prewarm-smoke") && _window is MainWindow virtualPrewarmMw)
            return await RunVirtualResourcePrewarmSmokeAsync(cli, windowActivatedMs, virtualPrewarmMw);

        if (HasArg(cli, "--resource-cache-smoke-bundle") && _window is MainWindow resourceCacheMw)
            return await RunResourceCacheSmokeBundleAsync(cli, windowActivatedMs, resourceCacheMw);

        if (HasArg(cli, "--theme-render-smoke") && _window is MainWindow themeMw)
            return await RunThemeRenderSmokeAsync(cli, windowActivatedMs, themeMw);

        if (HasArg(cli, "--visual-layout-smoke") && _window is MainWindow visualMw)
            return await RunVisualLayoutSmokeAsync(cli, windowActivatedMs, visualMw);

        if (HasArg(cli, "--community-cursor-layout-smoke") && _window is MainWindow cursorLayoutMw)
            return await RunCommunityCursorLayoutSmokeAsync(cli, windowActivatedMs, cursorLayoutMw);
        if (HasArg(cli, "--visual-capture-smoke") && _window is MainWindow captureMw)
            return await RunVisualCaptureSmokeAsync(cli, windowActivatedMs, captureMw);

        if (HasArg(cli, "--visual-size-smoke") && _window is MainWindow sizeMw)
            return await RunVisualSizeSmokeAsync(cli, windowActivatedMs, sizeMw);

        if (HasArg(cli, "--page-scroll-input-smoke") && _window is MainWindow pageScrollMw)
            return await RunPageScrollInputSmokeAsync(cli, windowActivatedMs, pageScrollMw);

        if (HasArg(cli, "--keyboard-accessibility-smoke") && _window is MainWindow keyboardMw)
            return await RunKeyboardAccessibilitySmokeAsync(cli, windowActivatedMs, keyboardMw);

        if (HasArg(cli, "--keyboard-activation-smoke") && _window is MainWindow activationMw)
            return await RunKeyboardActivationSmokeAsync(cli, windowActivatedMs, activationMw);

        if (HasArg(cli, "--section-tab-smoke") && _window is MainWindow sectionTabMw)
            return await RunSectionTabSmokeAsync(cli, windowActivatedMs, sectionTabMw);

        if (HasArg(cli, "--navigation-race-smoke") && _window is MainWindow navigationRaceMw)
            return await RunNavigationRaceSmokeAsync(cli, windowActivatedMs, navigationRaceMw);

        if (HasArg(cli, "--storage-stale-cache-smoke") && _window is MainWindow storageStaleMw)
            return await RunStorageStaleCacheSmokeAsync(cli, windowActivatedMs, storageStaleMw);

        if (HasArg(cli, "--gpu-stale-cache-smoke") && _window is MainWindow gpuStaleMw)
            return await RunGpuStaleCacheSmokeAsync(cli, windowActivatedMs, gpuStaleMw);

        if (HasArg(cli, "--debloat-dialog-filter-smoke") && _window is MainWindow debloatDialogMw)
            return await RunDebloatDialogFilterSmokeAsync(cli, windowActivatedMs, debloatDialogMw);

        if (HasArg(cli, "--gpu-deferred-render-smoke") && _window is MainWindow gpuDeferredMw)
            return await RunGpuDeferredRenderSmokeAsync(cli, windowActivatedMs, gpuDeferredMw);

        if (HasArg(cli, "--process-hardening-smoke"))
            return await RunProcessHardeningSmokeAsync(cli, windowActivatedMs);

        if (HasArg(cli, "--full-smoke") && _window is MainWindow fullMw)
            return await RunFullSmokeAsync(cli, windowActivatedMs, fullMw);
        if (HasArg(cli, "--startup-smoke"))
            return await RunStartupSmokeAsync(cli, windowActivatedMs);

        if (HasArg(cli, "--power-preview") && _window is MainWindow powerPreviewMw)
            return await RunPowerPreviewAsync(cli, windowActivatedMs, powerPreviewMw);

        if (HasArg(cli, "--power-ui-smoke") && _window is MainWindow powerMw)
            return await RunPowerUiSmokeAsync2(cli, windowActivatedMs, powerMw);

        if (HasArg(cli, "--nic-ui-smoke") && _window is MainWindow nicMw)
            return await RunNicUiSmokeAsync(cli, windowActivatedMs, nicMw);

        if (HasArg(cli, "--mtu-smoke") && _window is MainWindow mtuMw)
            return await RunMtuSmokeAsync(cli, windowActivatedMs, mtuMw);

        if (HasArg(cli, "--mtu-probe-smoke") && _window is MainWindow mtuProbeMw)
            return await RunMtuProbeSmokeAsync(cli, windowActivatedMs, mtuProbeMw);

        return false;
    }
}
