using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> LaunchDispatchPhaseAsync(string[] cli)
    {
        if (await DispatchDiagnosticsAsync(cli)) return true;

        if (TryRunCursorApplySmoke(cli)) return true;

        if (await DispatchTestsAsync(cli)) return true;

        if (await DispatchRepairAsync(cli)) return true;

        if (await DispatchAiAsync(cli)) return true;

        if (await DispatchRegistryAsync(cli)) return true;

        if (await DispatchTweaksAsync(cli)) return true;

        if (await DispatchPowerNetworkAsync(cli)) return true;
        if (await DispatchStorageAsync(cli)) return true;

        if (await DispatchWorkersAsync(cli)) return true;
        if (await DispatchIntegrationsAsync(cli)) return true;
        if (await DispatchPipelineAsync(cli)) return true;
        return false;
    }

    private async Task<(bool Handled, bool SmokeMode, long WindowActivatedMs)> LaunchWindowPhase(string[] cli, bool smokeMode)
    {
        Task<bool>? crashLoopStartupTask = !smokeMode
            ? Task.Run(() => CrashLoopGuardService.BeginStartup(AppVersion))
            : null;
        if (!smokeMode && !_ownsSingleInstanceMutex && !TryAcquireSingleInstance())
        {
            LogService.Info("startup", "SECOND_INSTANCE_BLOCKED_BEFORE_WINDOW");
            Environment.Exit(0);
            return (true, smokeMode, 0);
        }

        StartupDiagnostics.Mark("MainWindow.Create");
        _window = new MainWindow();
        _window.Closed += (_, _) =>
        {
            try { _lifetimeCts.Cancel(); } catch { }
            HardwareChangeMonitorService.Stop();
            ReleaseSingleInstance();
        };
        StartupDiagnostics.Mark("MainWindow.Created");
        if (crashLoopStartupTask != null)
            await crashLoopStartupTask;
        IsSmokeUi = smokeMode;
        if (smokeMode) ShowSmokeWindowWithoutActivation(_window);
        else _window.Activate();
        StartupDiagnostics.Mark("Window.Activated");
        long windowActivatedMs = StartupDiagnostics.ElapsedMilliseconds;

        if (!smokeMode)
            SafeTaskService.Forget(RunLegacyShortcutOverlayMigrationAsync(_lifetimeCts.Token), "startup", "Legacy shortcut overlay migration");

        // Všechny nenutné disk/WMI operace až po prvním renderu.
        // Critical leak measures navigation retention in an otherwise quiescent process;
        // the delayed +6s build revalidation is covered by dedicated drift/revalidation gates.
        if (!HasArg(cli, "--critical-leak-smoke"))
            SafeTaskService.Forget(RunWindowsBuildRevalidationAsync(_lifetimeCts.Token), "startup", "Windows build revalidation");
        if (!smokeMode)
        {
            SafeTaskService.Forget(RunHardwareChangeMonitorStartAsync(_lifetimeCts.Token), "startup", "Hardware change monitor start");
            SafeTaskService.Forget(RunPendingTransactionRecoveryAsync(_lifetimeCts.Token), "startup", "Pending transaction recovery");
            SafeTaskService.Forget(IdlePrewarmService.RunAsync(_lifetimeCts.Token), "startup", "Idle prewarm");
        }
        return (false, smokeMode, windowActivatedMs);
    }
}

