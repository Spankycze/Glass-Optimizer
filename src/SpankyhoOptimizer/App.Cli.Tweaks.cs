using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchTweaksAsync(string[] cli)
    {
        if (HasArg(cli, "--generic-dword-mutation-smoke"))
            return await RunGenericDwordMutationSmokeAsync(cli);

        if (HasArg(cli, "--uar-mutation-smoke"))
            return await RunUarMutationSmokeAsync(cli);

        if (HasArg(cli, "--speech-model-mutation-smoke"))
            return await RunSpeechModelMutationSmokeAsync(cli);

        if (HasArg(cli, "--ceip-mutation-smoke"))
            return await RunCeipMutationSmokeAsync(cli);

        if (HasArg(cli, "--native-power-task-mutation-smoke"))
            return await RunNativePowerTaskMutationSmokeAsync(cli);

        if (HasArg(cli, "--pchealth-mutation-smoke"))
            return await RunPchealthMutationSmokeAsync(cli);

        if (HasArg(cli, "--wallpaper-quality-mutation-smoke"))
            return await RunWallpaperQualityMutationSmokeAsync(cli);

        if (HasArg(cli, "--store-autoupdate-mutation-smoke"))
            return await RunStoreAutoupdateMutationSmokeAsync(cli);

        if (HasArg(cli, "--lockscreen-timeout-mutation-smoke"))
            return await RunLockscreenTimeoutMutationSmokeAsync(cli);

        if (HasArg(cli, "--theme-mode-mutation-smoke"))
            return await RunThemeModeMutationSmokeAsync(cli);

        if (HasArg(cli, "--exe-warnings-mutation-smoke"))
            return await RunExeWarningsMutationSmokeAsync(cli);

        if (HasArg(cli, "--gallery-mutation-smoke"))
            return await RunGalleryMutationSmokeAsync(cli);

        if (HasArg(cli, "--service-start-mutation-smoke"))
            return await RunServiceStartMutationSmokeAsync(cli);

        if (HasArg(cli, "--onedrive-nav-mutation-smoke"))
            return await RunOnedriveNavMutationSmokeAsync(cli);

        if (HasArg(cli, "--explorer-home-mutation-smoke"))
            return await RunExplorerHomeMutationSmokeAsync(cli);

        if (HasArg(cli, "--this-pc-folders-mutation-smoke"))
            return await RunThisPcFoldersMutationSmokeAsync(cli);

        if (HasArg(cli, "--desktop-icons-mutation-smoke"))
            return await RunDesktopIconsMutationSmokeAsync(cli);

        if (HasArg(cli, "--classic-menu-mutation-smoke"))
            return await RunClassicMenuMutationSmokeAsync(cli);

        if (HasArg(cli, "--start-layout-mutation-smoke"))
            return await RunStartLayoutMutationSmokeAsync(cli);

        if (HasArg(cli, "--multi-string-mutation-smoke"))
            return await RunMultiStringMutationSmokeAsync(cli);

        if (HasArg(cli, "--string-tweak-mutation-smoke"))
            return await RunStringTweakMutationSmokeAsync(cli);

        if (HasArg(cli, "--filter-keys-shortcut-smoke"))
            return await RunFilterKeysShortcutSmokeAsync(cli);

        if (HasArg(cli, "--cabc-mutation-smoke"))
            return await RunCabcMutationSmokeAsync(cli);

        if (HasArg(cli, "--location-extras-mutation-smoke"))
            return await RunLocationExtrasMutationSmokeAsync(cli);

        if (HasArg(cli, "--setting-sync-mutation-smoke"))
            return await RunSettingSyncMutationSmokeAsync(cli);

        if (HasArg(cli, "--realtek-idle-mutation-smoke"))
            return await RunRealtekIdleMutationSmokeAsync(cli);

        if (HasArg(cli, "--pointer-precision-mutation-smoke"))
            return await RunPointerPrecisionMutationSmokeAsync(cli);

        if (HasArg(cli, "--rotating-lock-screen-mutation-smoke"))
            return await RunRotatingLockScreenMutationSmokeAsync(cli);

        if (HasArg(cli, "--type-overlay-mutation-smoke"))
            return await RunTypeOverlayMutationSmokeAsync(cli);

        if (HasArg(cli, "--desktop-shadow-mutation-smoke"))
            return await RunDesktopShadowMutationSmokeAsync(cli);

        if (HasArg(cli, "--explorer-hubmode-mutation-smoke"))
            return await RunExplorerHubmodeMutationSmokeAsync(cli);

        if (HasArg(cli, "--tips-toast-mutation-smoke"))
            return await RunTipsToastMutationSmokeAsync(cli);

        if (HasArg(cli, "--security-notifications-mutation-smoke"))
            return await RunSecurityNotificationsMutationSmokeAsync(cli);

        return false;
    }
}
