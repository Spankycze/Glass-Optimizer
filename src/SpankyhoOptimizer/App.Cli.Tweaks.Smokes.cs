using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunGenericDwordMutationSmokeAsync(string[] cli)
    {
            try
            {
                await TweakFactory.RunDwordMutationSmokeAsync();
                LogService.Info("GENERIC_DWORD_MUTATION_SMOKE_OK cases=19 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GENERIC_DWORD_MUTATION_SMOKE_FAIL", ex); Environment.Exit(105); }
            return true;
    }

    private async Task<bool> RunUarMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunUarMutationSmokeAsync();
                LogService.Info("UAR_MUTATION_SMOKE_OK cases=25 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("UAR_MUTATION_SMOKE_FAIL", ex); Environment.Exit(104); }
            return true;
    }

    private async Task<bool> RunSpeechModelMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunSpeechModelMutationSmokeAsync();
                LogService.Info("SPEECH_MODEL_MUTATION_SMOKE_OK cases=25 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SPEECH_MODEL_MUTATION_SMOKE_FAIL", ex); Environment.Exit(103); }
            return true;
    }

    private async Task<bool> RunCeipMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunCeipMutationSmokeAsync();
                LogService.Info("CEIP_MUTATION_SMOKE_OK cases=25 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("CEIP_MUTATION_SMOKE_FAIL", ex); Environment.Exit(102); }
            return true;
    }

    private async Task<bool> RunNativePowerTaskMutationSmokeAsync(string[] cli)
    {
            try
            {
                await PerformanceProfilesService.RunNativeMutationSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("NATIVE_MUTATION_SMOKE_FAIL", ex); Environment.Exit(150); }
            return true;
    }

    private async Task<bool> RunPchealthMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunPcHealthMutationSmokeAsync();
                LogService.Info("PCHEALTH_MUTATION_SMOKE_OK cases=23 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PCHEALTH_MUTATION_SMOKE_FAIL", ex); Environment.Exit(101); }
            return true;
    }

    private async Task<bool> RunWallpaperQualityMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunWallpaperQualityMutationSmokeAsync();
                LogService.Info("WALLPAPER_QUALITY_MUTATION_SMOKE_OK cases=18 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("WALLPAPER_QUALITY_MUTATION_SMOKE_FAIL", ex); Environment.Exit(100); }
            return true;
    }

    private async Task<bool> RunStoreAutoupdateMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunStoreUpdatesMutationSmokeAsync();
                LogService.Info("STORE_AUTOUPDATE_MUTATION_SMOKE_OK cases=25 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("STORE_AUTOUPDATE_MUTATION_SMOKE_FAIL", ex); Environment.Exit(98); }
            return true;
    }

    private async Task<bool> RunLockscreenTimeoutMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunLockScreenTimeoutMutationSmokeAsync();
                LogService.Info("LOCKSCREEN_TIMEOUT_MUTATION_SMOKE_OK cases=18 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("LOCKSCREEN_TIMEOUT_MUTATION_SMOKE_FAIL", ex); Environment.Exit(99); }
            return true;
    }

    private async Task<bool> RunThemeModeMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunThemeModeMutationSmokeAsync();
                LogService.Info("THEME_MODE_MUTATION_SMOKE_OK cases=19 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("THEME_MODE_MUTATION_SMOKE_FAIL", ex); Environment.Exit(97); }
            return true;
    }

    private async Task<bool> RunExeWarningsMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunExeWarningsMutationSmokeAsync();
                LogService.Info("EXE_WARNINGS_MUTATION_SMOKE_OK cases=22 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("EXE_WARNINGS_MUTATION_SMOKE_FAIL", ex); Environment.Exit(96); }
            return true;
    }

    private async Task<bool> RunGalleryMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunGalleryMutationSmokeAsync();
                LogService.Info("GALLERY_MUTATION_SMOKE_OK cases=20 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GALLERY_MUTATION_SMOKE_FAIL", ex); Environment.Exit(95); }
            return true;
    }

    private async Task<bool> RunServiceStartMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunServiceStartMutationSmokeAsync();
                LogService.Info("SERVICE_START_MUTATION_SMOKE_OK cases=20 windowsServiceChanges=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SERVICE_START_MUTATION_SMOKE_FAIL", ex); Environment.Exit(94); }
            return true;
    }

    private async Task<bool> RunOnedriveNavMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunOneDriveNavMutationSmokeAsync();
                LogService.Info("ONEDRIVE_NAV_MUTATION_SMOKE_OK cases=19 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("ONEDRIVE_NAV_MUTATION_SMOKE_FAIL", ex); Environment.Exit(93); }
            return true;
    }

    private async Task<bool> RunExplorerHomeMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunExplorerHomeMutationSmokeAsync();
                LogService.Info("EXPLORER_HOME_MUTATION_SMOKE_OK cases=16 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("EXPLORER_HOME_MUTATION_SMOKE_FAIL", ex); Environment.Exit(92); }
            return true;
    }

    private async Task<bool> RunThisPcFoldersMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunThisPcFolderMutationSmokeAsync();
                LogService.Info("THIS_PC_FOLDERS_MUTATION_SMOKE_OK cases=16 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("THIS_PC_FOLDERS_MUTATION_SMOKE_FAIL", ex); Environment.Exit(90); }
            return true;
    }

    private async Task<bool> RunDesktopIconsMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunDesktopIconsMutationSmokeAsync();
                LogService.Info("DESKTOP_ICONS_MUTATION_SMOKE_OK cases=13 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("DESKTOP_ICONS_MUTATION_SMOKE_FAIL", ex); Environment.Exit(89); }
            return true;
    }

    private async Task<bool> RunClassicMenuMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunClassicMenuMutationSmokeAsync();
                LogService.Info("CLASSIC_MENU_MUTATION_SMOKE_OK cases=15 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("CLASSIC_MENU_MUTATION_SMOKE_FAIL", ex); Environment.Exit(88); }
            return true;
    }

    private async Task<bool> RunStartLayoutMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunStartLayoutMutationSmokeAsync();
                LogService.Info("START_LAYOUT_MUTATION_SMOKE_OK cases=14 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("START_LAYOUT_MUTATION_SMOKE_FAIL", ex); Environment.Exit(87); }
            return true;
    }

    private async Task<bool> RunMultiStringMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunMultiStringMutationSmokeAsync();
                LogService.Info("MULTI_STRING_MUTATION_SMOKE_OK cases=14 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("MULTI_STRING_MUTATION_SMOKE_FAIL", ex); Environment.Exit(86); }
            return true;
    }

    private async Task<bool> RunStringTweakMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunStringTweakMutationSmokeAsync();
                LogService.Info("STRING_TWEAK_MUTATION_SMOKE_OK cases=13 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("STRING_TWEAK_MUTATION_SMOKE_FAIL", ex); Environment.Exit(85); }
            return true;
    }
}

