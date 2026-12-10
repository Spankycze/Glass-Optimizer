using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunVisualSizeSmokeAsync(string[] cli, long windowActivatedMs, MainWindow sizeMw)
    {
            try { await sizeMw.RunVisualSizeMatrixSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("VISUAL_SIZE_SMOKE_FAIL", ex); Environment.Exit(79); }
            return true;
    }

    private async Task<bool> RunPageScrollInputSmokeAsync(string[] cli, long windowActivatedMs, MainWindow pageScrollMw)
    {
            try { await pageScrollMw.RunPageScrollInputSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("PAGE_SCROLL_INPUT_SMOKE_FAIL", ex); Environment.Exit(84); }
            return true;
    }

    private async Task<bool> RunKeyboardAccessibilitySmokeAsync(string[] cli, long windowActivatedMs, MainWindow keyboardMw)
    {
            try { await keyboardMw.RunKeyboardAccessibilitySmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("KEYBOARD_ACCESSIBILITY_SMOKE_FAIL", ex); Environment.Exit(80); }
            return true;
    }

    private async Task<bool> RunKeyboardActivationSmokeAsync(string[] cli, long windowActivatedMs, MainWindow activationMw)
    {
            try
            {
                activationMw.Activate();
                await Task.Delay(100);
                await activationMw.RunKeyboardActivationSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("KEYBOARD_ACTIVATION_SMOKE_FAIL", ex); Environment.Exit(81); }
            return true;
    }

    private async Task<bool> RunSectionTabSmokeAsync(string[] cli, long windowActivatedMs, MainWindow sectionTabMw)
    {
            try { await sectionTabMw.RunSectionTabTraversalSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("SECTION_TAB_SMOKE_FAIL", ex); Environment.Exit(82); }
            return true;
    }

    private async Task<bool> RunNavigationRaceSmokeAsync(string[] cli, long windowActivatedMs, MainWindow navigationRaceMw)
    {
            try { await navigationRaceMw.RunNavigationRaceSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("NAVIGATION_RACE_SMOKE_FAIL", ex); Environment.Exit(83); }
            return true;
    }

    private async Task<bool> RunStorageStaleCacheSmokeAsync(string[] cli, long windowActivatedMs, MainWindow storageStaleMw)
    {
            try
            {
                await Task.Delay(250);
                await storageStaleMw.RunStorageStaleCacheNavigationSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("STORAGE_STALE_CACHE_SMOKE_FAIL", ex); Environment.Exit(99); }
            return true;
    }

    private async Task<bool> RunGpuStaleCacheSmokeAsync(string[] cli, long windowActivatedMs, MainWindow gpuStaleMw)
    {
            try
            {
                await Task.Delay(250);
                await gpuStaleMw.RunGpuStaleCacheNavigationSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GPU_STALE_CACHE_SMOKE_FAIL", ex); Environment.Exit(98); }
            return true;
    }

    private async Task<bool> RunDebloatDialogFilterSmokeAsync(string[] cli, long windowActivatedMs, MainWindow debloatDialogMw)
    {
            try
            {
                await debloatDialogMw.RunDebloatDialogFilterSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("DEBLOAT_DIALOG_FILTER_SMOKE_FAIL", ex);
                Environment.Exit(95);
            }
            return true;
    }

    private async Task<bool> RunGpuDeferredRenderSmokeAsync(string[] cli, long windowActivatedMs, MainWindow gpuDeferredMw)
    {
            try
            {
                await Task.Delay(250);
                await gpuDeferredMw.RunGpuDeferredRenderSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GPU_DEFERRED_RENDER_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private async Task<bool> RunProcessHardeningSmokeAsync(string[] cli, long windowActivatedMs)
    {
            try
            {
                await ProcessRunner.RunHardeningSmokeAsync();
                LogService.Info("PROCESS_HARDENING_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("PROCESS_HARDENING_SMOKE_FAIL", ex);
                Environment.Exit(68);
            }
            return true;
    }
}

