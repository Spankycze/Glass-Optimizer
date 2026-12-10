using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunFilterKeysShortcutSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunFilterKeysShortcutSmokeAsync();
                LogService.Info("FILTER_KEYS_SHORTCUT_SMOKE_OK cases=12 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("FILTER_KEYS_SHORTCUT_SMOKE_FAIL", ex); Environment.Exit(84); }
            return true;
    }

    private async Task<bool> RunCabcMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunCabcMutationSmokeAsync();
                LogService.Info("CABC_MUTATION_SMOKE_OK cases=12 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("CABC_MUTATION_SMOKE_FAIL", ex); Environment.Exit(83); }
            return true;
    }

    private async Task<bool> RunLocationExtrasMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunLocationExtrasMutationSmokeAsync();
                LogService.Info("LOCATION_EXTRAS_MUTATION_SMOKE_OK cases=11 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("LOCATION_EXTRAS_MUTATION_SMOKE_FAIL", ex); Environment.Exit(82); }
            return true;
    }

    private async Task<bool> RunSettingSyncMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunSettingSyncMutationSmokeAsync();
                LogService.Info("SETTING_SYNC_MUTATION_SMOKE_OK cases=11 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SETTING_SYNC_MUTATION_SMOKE_FAIL", ex); Environment.Exit(81); }
            return true;
    }

    private async Task<bool> RunRealtekIdleMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunRealtekIdleMutationSmokeAsync();
                LogService.Info("REALTEK_IDLE_MUTATION_SMOKE_OK cases=11 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("REALTEK_IDLE_MUTATION_SMOKE_FAIL", ex); Environment.Exit(80); }
            return true;
    }

    private async Task<bool> RunPointerPrecisionMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunPointerPrecisionMutationSmokeAsync();
                LogService.Info("POINTER_PRECISION_MUTATION_SMOKE_OK cases=11 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POINTER_PRECISION_MUTATION_SMOKE_FAIL", ex); Environment.Exit(79); }
            return true;
    }

    private async Task<bool> RunRotatingLockScreenMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunRotatingLockScreenMutationSmokeAsync();
                LogService.Info("ROTATING_LOCK_SCREEN_MUTATION_SMOKE_OK cases=10 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("ROTATING_LOCK_SCREEN_MUTATION_SMOKE_FAIL", ex); Environment.Exit(78); }
            return true;
    }

    private async Task<bool> RunTypeOverlayMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunTypeOverlayMutationSmokeAsync();
                LogService.Info("TYPE_OVERLAY_MUTATION_SMOKE_OK cases=10 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("TYPE_OVERLAY_MUTATION_SMOKE_FAIL", ex); Environment.Exit(77); }
            return true;
    }

    private async Task<bool> RunDesktopShadowMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunDesktopLabelShadowMutationSmokeAsync();
                LogService.Info("DESKTOP_SHADOW_MUTATION_SMOKE_OK cases=10 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("DESKTOP_SHADOW_MUTATION_SMOKE_FAIL", ex); Environment.Exit(76); }
            return true;
    }

    private async Task<bool> RunExplorerHubmodeMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunExplorerHubModeMutationSmokeAsync();
                LogService.Info("EXPLORER_HUBMODE_MUTATION_SMOKE_OK cases=9 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("EXPLORER_HUBMODE_MUTATION_SMOKE_FAIL", ex); Environment.Exit(75); }
            return true;
    }

    private async Task<bool> RunTipsToastMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunTipsToastMutationSmokeAsync();
                LogService.Info("TIPS_TOAST_MUTATION_SMOKE_OK cases=8 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("TIPS_TOAST_MUTATION_SMOKE_FAIL", ex); Environment.Exit(74); }
            return true;
    }

    private async Task<bool> RunSecurityNotificationsMutationSmokeAsync(string[] cli)
    {
            try
            {
                await GTweakPortCatalog.RunSecurityNotificationsMutationSmokeAsync();
                LogService.Info("SECURITY_NOTIFICATIONS_MUTATION_SMOKE_OK cases=5 windowsWrites=0");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SECURITY_NOTIFICATIONS_MUTATION_SMOKE_FAIL", ex); Environment.Exit(73); }
            return true;
    }
}

