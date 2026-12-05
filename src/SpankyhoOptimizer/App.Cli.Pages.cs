using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchPagesAsync(string[] cli)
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
        if (HasArg(cli, "--startup-render-smoke") && _window is MainWindow startupRenderMw)
        {
            try
            {
                await Task.Delay(500);
                await startupRenderMw.RunStartupRenderSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("STARTUP_RENDER_SMOKE_FAIL", ex);
                Environment.Exit(59);
            }
            return true;
        }

        if (HasArg(cli, "--power-render-smoke") && _window is MainWindow powerRenderMw)
        {
            try
            {
                await Task.Delay(500);
                await powerRenderMw.RunPowerRenderSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("POWER_RENDER_SMOKE_FAIL", ex);
                Environment.Exit(58);
            }
            return true;
        }

        if (HasArg(cli, "--power-ui-smoke") && _window is MainWindow powerUiMw)
        {
            try
            {
                await Task.Delay(500);
                await powerUiMw.RunPowerUiSmokeAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("POWER_UI_SMOKE_FAIL", ex);
                Environment.Exit(55);
            }
            return true;
        }

        if (HasArg(cli, "--power-window-backend-smoke"))
        {
            try
            {
                await Task.Delay(500);
                LogService.Info("POWER_WINDOW_BACKEND_SMOKE_START");
                string result = await PerformanceProfilesService.ApplyPerformancePowerProfileAsync();
                LogService.Info("POWER_WINDOW_BACKEND_SMOKE_BACKEND_OK | " + result.Replace(Environment.NewLine, " | "));
                await Task.Delay(1500);
                LogService.Info("POWER_WINDOW_BACKEND_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("POWER_WINDOW_BACKEND_SMOKE_FAIL", ex);
                Environment.Exit(56);
            }
            return true;
        }

        if (HasArg(cli, "--drivers-ui-smoke") && _window is MainWindow driversMw)
        {
            await Task.Delay(500);
            await driversMw.RunDriversUiSmokeAsync();
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--task-scheduler-ui-smoke") && _window is MainWindow taskMw)
        {
            await Task.Delay(500);
            await taskMw.RunTaskSchedulerUiSmokeAsync();
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--regression-smoke") && _window is MainWindow regressionMw)
        {
            await Task.Delay(500);
            await regressionMw.RunRegressionSmokeTestAsync();
            Environment.Exit(0);
            return true;
        }

        if (HasArg(cli, "--soak-smoke") && _window is MainWindow soakMw)
        {
            await Task.Delay(500);
            try { await soakMw.RunSoakAuditAsync(settleStartup: true); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("SOAK_SMOKE_FAIL", ex); Environment.Exit(51); }
            return true;
        }

        if (HasArg(cli, "--critical-leak-smoke") && _window is MainWindow criticalLeakMw)
        {
            await Task.Delay(500);
            try { await criticalLeakMw.RunCriticalSectionLeakAuditAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("CRITICAL_LEAK_SMOKE_FAIL", ex); Environment.Exit(52); }
            return true;
        }

        if (HasArg(cli, "--ui-cache-residency-smoke") && _window is MainWindow cacheResidencyMw)
        {
            await Task.Delay(500);
            try { await cacheResidencyMw.RunUiCacheResidencyAuditAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("UI_CACHE_RESIDENCY_SMOKE_FAIL", ex); Environment.Exit(55); }
            return true;
        }

        if (HasArg(cli, "--nav500-smoke") && _window is MainWindow nav500Mw)
        {
            await Task.Delay(500);
            try { await nav500Mw.RunNavigation500SoakAuditAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("NAV500_SMOKE_FAIL", ex); Environment.Exit(54); }
            return true;
        }

        if (HasArg(cli, "--navigation-tail-smoke") && _window is MainWindow navTailMw)
        {
            await Task.Delay(500);
            try { await navTailMw.RunNavigationTailLatencySmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("NAV_TAIL_SMOKE_FAIL", ex); Environment.Exit(52); }
            return true;
        }

        return false;
    }
}
