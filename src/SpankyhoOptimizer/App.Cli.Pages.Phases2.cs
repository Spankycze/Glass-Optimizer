using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchPagesTailAsync(string[] cli)
    {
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
            await Task.Delay(200);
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

