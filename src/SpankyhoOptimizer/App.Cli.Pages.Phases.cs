using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchPagesCoreAsync(string[] cli)
    {
        if (HasArg(cli, "--exostenza-ui-smoke") && _window is MainWindow exMw)
        {
            bool keepOpen = HasArg(cli, "--keep-open");
            if (keepOpen)
            {
                exMw.Title = "Glass Optimizer — NÁHLED";
                IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(exMw);
                var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
                appWindow.IsShownInSwitchers = true;
                if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter previewPresenter)
                    previewPresenter.IsAlwaysOnTop = true;
                SetWindowPos(hwnd, IntPtr.Zero, 80, 60, 1320, 860, SwpNoZOrder);
                exMw.Activate();
            }
            await Task.Delay(500);
            if (keepOpen && HasArg(cli, "--tweak-confirm-preview"))
                await exMw.RunTweakConfirmationPreviewAsync();
            else
                await exMw.RunExostenzaUiSmokeAsync();
            if (!keepOpen) Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--glass-stability-smoke") && _window is MainWindow glassStabilityMw)
        {
            try { await Task.Delay(350); await glassStabilityMw.RunGlassStabilitySmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("GLASS_STABILITY_SMOKE_FAIL", ex); Environment.Exit(55); }
            return true;
        }
        if (HasArg(cli, "--desktop-status-notification-smoke") && _window is MainWindow statusPopupMw)
        {
            await Task.Delay(350);
            await statusPopupMw.RunDesktopStatusNotificationSmokeAsync(HasArg(cli, "--show-status-popup"));
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--desktop-update-notification-smoke") && _window is MainWindow updatePopupMw)
        {
            await Task.Delay(350);
            await updatePopupMw.RunDesktopUpdateNotificationSmokeAsync(HasArg(cli, "--show-update-popup"), HasArg(cli, "--exostenza-preview"));
            LogService.Info("DESKTOP_UPDATE_NOTIFICATION_SMOKE_OK");
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--top-updater-smoke") && _window is MainWindow topUpdaterMw)
        {
            await Task.Delay(350);
            await topUpdaterMw.RunTopUpdaterPreviewSmokeAsync(captureScreenshots: HasArg(cli, "--capture"));
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--dialog-lifecycle-smoke") && _window is MainWindow dialogMw)
        {
            await Task.Delay(250);
            LogService.Info(dialogMw.RunDialogLifecycleSmoke());
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--section-smoke") && _window is MainWindow sectionMw)
        {
            await Task.Delay(500);
            await sectionMw.RunSectionSmokeTestAsync();
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--lazy-actionbar-smoke") && _window is MainWindow lazyActionBarMw)
        {
            try
            {
                await lazyActionBarMw.RunLazyActionBarSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("ACTIONBAR_LAZY_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
        }

        if (HasArg(cli, "--hero-action-deferred-smoke") && _window is MainWindow heroActionMw)
        {
            try
            {
                await heroActionMw.RunHeroActionDeferredSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("HERO_ACTION_DEFERRED_SMOKE_FAIL", ex);
                Environment.Exit(68);
            }
            return true;
        }

        if (HasArg(cli, "--deferred-titlebar-smoke") && _window is MainWindow deferredTitlebarMw)
        {
            try
            {
                await deferredTitlebarMw.RunDeferredTitlebarSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("DEFERRED_TITLEBAR_SMOKE_FAIL", ex);
                Environment.Exit(76);
            }
            return true;
        }

        if (HasArg(cli, "--background-activity-cache-smoke") && _window is MainWindow backgroundCacheMw)
        {
            try
            {
                await Task.Delay(500);
                await backgroundCacheMw.RunBackgroundActivityCacheSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("BACKGROUND_ACTIVITY_CACHE_SMOKE_FAIL", ex);
                Environment.Exit(94);
            }
            return true;
        }
        return false;
    }
}

