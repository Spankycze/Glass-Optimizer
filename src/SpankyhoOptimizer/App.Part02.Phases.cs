using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private async Task<(bool Handled, bool RuntimeReadyProbe, long WindowActivatedMs)> LaunchNormalStartupPhaseAAsync(string[] cli, bool smokeMode)
    {
        if (!smokeMode && HasArg(cli, "--safe-mode"))
            CrashLoopGuardService.ForceSafeMode();

        bool runtimeReadyProbe = cli.Any(x => x.StartsWith("--runtime-ready-file=", StringComparison.OrdinalIgnoreCase));
        // Readiness-only CLI must not touch persistent crash-loop history.
        Task<bool>? crashLoopStartupTask = !smokeMode && !runtimeReadyProbe
            ? Task.Run(() => CrashLoopGuardService.BeginStartup(AppVersion))
            : null;
        if (!smokeMode && !runtimeReadyProbe && !_ownsSingleInstanceMutex && !await AcquireSingleInstanceWithHandoffAsync())
        {
            LogService.Info("startup", "SECOND_INSTANCE_HANDOFF_FAILED_BEFORE_WINDOW");
            Environment.Exit(0);
            return (true, runtimeReadyProbe, 0);
        }

        StartupDiagnostics.Mark("MainWindow.Create");
        _window = new MainWindow();
        var mainWindow = _window as MainWindow;
        _window.Closed += (_, _) =>
        {
            try { mainWindow?.ShutdownActiveOperations(); } catch { }
            try { _lifetimeCts.Cancel(); } catch { }
            HardwareChangeMonitorService.Stop();
            ReleaseSingleInstance();
        };
        StartupDiagnostics.Mark("MainWindow.Created");

        IsSmokeUi = smokeMode || runtimeReadyProbe;
        if (IsSmokeUi) ShowSmokeWindowWithoutActivation(_window);
        else _window.Activate();
        StartupDiagnostics.Mark("Window.Activated");
        long windowActivatedMs = StartupDiagnostics.ElapsedMilliseconds;

        // Crash-loop persistence starts in parallel before MainWindow creation, but disk/registry
        // latency must never block the first visible frame. Await it only after activation so
        // CompleteStartup still observes a finished BeginStartup transaction.
        if (crashLoopStartupTask != null)
            await crashLoopStartupTask;

        if (!smokeMode && !runtimeReadyProbe)
        {
            SafeTaskService.Forget(
                WatchSingleInstanceHandoffAsync(_window, _lifetimeCts.Token),
                "startup",
                "Single-instance handoff watcher");
            // Defer non-critical post-activation housekeeping into a single sequential pipeline
            // so first paint does not compete with three concurrent ThreadPool jobs.
            SafeTaskService.ForgetDeferred(
                RunPostActivationHousekeepingAsync(),
                "startup",
                "Deferred post-activation housekeeping");
        }
        return (false, runtimeReadyProbe, windowActivatedMs);
    }

    private async Task<bool> LaunchSmokeStartupPhaseBAsync(string[] cli, bool smokeMode, string startupCorrelationId, long windowActivatedMs)
    {
        if (smokeMode)
        {
            using var startupSmokeScope = LogService.BeginScope("startup", startupCorrelationId);
            if (windowActivatedMs > 750)
                throw new InvalidOperationException($"Startup hot-path regression: Window.Activated at {windowActivatedMs} ms.");
            LogService.Info($"STARTUP_HOTPATH_SMOKE_OK activatedMs={windowActivatedMs}");
            StartupDiagnostics.Complete(synchronousFlush: true);

            if (HasArg(cli, "--startup-isolated-smoke-bundle"))
            {
                if (_window is not MainWindow startupBundleMw)
                    throw new InvalidOperationException("Startup isolated smoke bundle has no MainWindow.");

                var bundleSw = System.Diagnostics.Stopwatch.StartNew();
                await startupBundleMw.RunStartupOverviewVisualSmokeAsync();
                await startupBundleMw.RunDeferredTitlebarSmokeAsync();
                await startupBundleMw.RunLazyActionBarSmokeAsync();
                LogService.Info("startup", $"ACTIONBAR_LAZY_SMOKE_OK bundleMs={bundleSw.ElapsedMilliseconds}");
                LogService.Info("startup", "STARTUP_ISOLATED_SMOKE_BUNDLE_OK count=4");
            }

            Environment.Exit(0);
            return true;
        }
        return false;
    }

    private async Task LaunchReadinessPhaseCAsync(string[] cli, bool runtimeReadyProbe, string startupCorrelationId, long windowActivatedMs)
    {
        StartupDiagnostics.Complete();
        using var startupScope = LogService.BeginScope("startup", startupCorrelationId);
        if (!runtimeReadyProbe)
        {
            CrashLoopGuardService.CompleteStartup(AppVersion);

            // Readiness probes must not queue maintenance or touch the
            // installed fan agent, registry, service or user feature state.
            SafeTaskService.ForgetDeferred(
                RunPostReadyStartupMaintenanceAsync(_lifetimeCts.Token),
                "startup",
                "Post-ready startup maintenance");
            LogService.Info("startup", "Startup background prefetch disabled; heavy modules load on demand.");
        }

        string? explicitReadyArg = cli
            .FirstOrDefault(x => x.StartsWith("--runtime-ready-file=", StringComparison.OrdinalIgnoreCase));
        bool explicitReadiness = explicitReadyArg is not null;
        string? runtimeReadyFile = explicitReadyArg?
            .Substring("--runtime-ready-file=".Length)
            .Trim('"');
        if (!explicitReadiness && string.IsNullOrWhiteSpace(runtimeReadyFile))
            runtimeReadyFile = Environment.GetEnvironmentVariable("SPANKY_RUNTIME_READY_FILE");
        string isolatedMarker = string.Empty;
        if (explicitReadiness &&
            !TryValidateIsolatedReadinessMarkerPath(runtimeReadyFile, out isolatedMarker))
        {
            LogService.Error("startup", "RUNTIME_READY_INVALID_ISOLATED_MARKER_PATH");
            Environment.Exit(74);
            return;
        }
        if (!string.IsNullOrWhiteSpace(runtimeReadyFile))
        {
            try
            {
                string markerText =
                    $"version={AppVersion}{Environment.NewLine}activatedMs={windowActivatedMs}{Environment.NewLine}pid={Environment.ProcessId}{Environment.NewLine}";
                if (explicitReadiness)
                {
                    // FileMode.CreateNew rejects an existing marker even if
                    // another process creates it after path validation.
                    await using var marker = new FileStream(isolatedMarker, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None, 4096, useAsync: true);
                    await marker.WriteAsync(System.Text.Encoding.UTF8.GetBytes(markerText));
                    await marker.FlushAsync();
                }
                else
                {
                    string? readyDir = Path.GetDirectoryName(runtimeReadyFile);
                    if (!string.IsNullOrWhiteSpace(readyDir)) Directory.CreateDirectory(readyDir);
                    await File.WriteAllTextAsync(runtimeReadyFile, markerText);
                }
                LogService.Info("startup", $"RUNTIME_READY_SIGNAL_OK activatedMs={windowActivatedMs}");
                if (explicitReadiness)
                {
                    Environment.Exit(0);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogService.Error("startup", "Runtime readiness signal failed", ex);
                if (explicitReadiness)
                {
                    Environment.Exit(74);
                    return;
                }
            }
        }
    }
}

