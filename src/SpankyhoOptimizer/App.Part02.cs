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
    private async Task RunPostActivationHousekeepingAsync()
    {
        System.Threading.CancellationToken token = _lifetimeCts.Token;
        try
        {
            await Task.Delay(2500, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        // Migration is intentionally after first paint; only already-enabled
        // custom Explorer verbs are upgraded and smoke runs never touch HKCU.
        try { await MigrateContextCommandsDeferredAsync(_lifetimeCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) { LogService.Error("shell", "Native context menu upgrade failed", ex); }

        try { await CheckIntegrationUpdatesAfterStartupAsync(_lifetimeCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) { LogService.Error("integrations", "Deferred PowerShell Profile update discovery failed", ex); }

        // Never writes Windows without a user's explicit per-group approval in Settings.
        try { await WindowsDefaultGuardService.RunAsync(_lifetimeCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) { LogService.Error("settings", "Approved Windows default registry guard failed", ex); }
    }

    private async Task LaunchNormalStartupAsync(string[] cli, bool smokeMode, string startupCorrelationId)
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
            return;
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
            return;
        }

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

    private async Task RunPostReadyStartupMaintenanceAsync(System.Threading.CancellationToken token)
    {
        // Give the first interactive second to the shell/Overview before background cleanup,
        // revalidation and hardware monitors begin competing for CPU, disk and thread-pool time.
        await Task.Delay(900, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        int removedDataRoots = DataRootCleanupService.CleanupUserDataRoots();
        if (removedDataRoots > 0)
            LogService.Info("startup", $"DATA_ROOT_CLEANUP_OK removed={removedDataRoots}");

        // Task Scheduler, agent-version files and heartbeat/process checks may
        // block on disk or COM. Run them independently of the post-ready
        // continuation so they cannot delay other UI-facing background work.
        // Keep the order within this task (registration -> update -> startup).
        SafeTaskService.Forget(
            Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                BackgroundUpdateService.EnsureStartupRegistration();
                token.ThrowIfCancellationRequested();
                if (LianLiSlInfinityService.Detect().Present)
                {
                    FanProfileService.EnsureStartupAgentRegistered();
                    token.ThrowIfCancellationRequested();
                    FanProfileService.EnsureAgentUpdated();
                    token.ThrowIfCancellationRequested();
                    FanProfileService.StartAgentIfNeeded();
                }
                else
                {
                    FanProfileService.EnsureAiStartupAgentRegistered();
                    FanProfileService.StartAiAgentIfNeeded();
                }
            }, token),
            "startup", "Fan agent post-ready maintenance");

        SafeTaskService.Forget(RunLegacyCachePruningAsync(token), "startup", "Legacy cache pruning");
        SafeTaskService.Forget(RunLegacyShortcutOverlayMigrationAsync(token), "startup", "Legacy shortcut overlay migration");
        SafeTaskService.Forget(RunWindowsBuildRevalidationAsync(token), "startup", "Windows build revalidation");
        SafeTaskService.Forget(RunHardwareChangeMonitorStartAsync(token), "startup", "Hardware change monitor start");
        SafeTaskService.Forget(RunPendingTransactionRecoveryAsync(token), "startup", "Pending transaction recovery");
        SafeTaskService.Forget(IdlePrewarmService.RunAsync(token), "startup", "Idle prewarm");
    }

    // The legacy clone root is only a fallback, so the files the current root also
    // holds can never be read again, and only the staged host of the running
    // assembly version can ever be launched. Thousands of small deletes run
    // detached and pay once: after the first pass both prunes find nothing left.
    private async Task RunLegacyCachePruningAsync(System.Threading.CancellationToken token)
    {
        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            DataRootCleanupService.PruneUnreachableUpstreamCache();
            DataRootCleanupService.PruneUnreachableRuntimeHostStages();
        }, token).ConfigureAwait(false);
    }

    private async Task<bool> AcquireSingleInstanceWithHandoffAsync()
    {
        if (TryAcquireSingleInstance())
        {
            TryDeleteSingleInstanceHandoffRequest();
            return true;
        }

        ReleaseSingleInstance();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SingleInstanceHandoffPath)!);
            string? openSection = Array.Find(
                Environment.GetCommandLineArgs(),
                x => x.StartsWith("--open-section=", StringComparison.OrdinalIgnoreCase));
            string sectionLine = openSection == null
                ? string.Empty
                : $"section={openSection.Substring("--open-section=".Length).Trim()}{Environment.NewLine}";

            await WriteSingleInstanceHandoffAsync(
                $"action=activate{Environment.NewLine}{sectionLine}pid={Environment.ProcessId}{Environment.NewLine}version={AppVersion}{Environment.NewLine}utc={DateTime.UtcNow:O}{Environment.NewLine}");
            LogService.Info("startup", "SECOND_INSTANCE_ACTIVATE_REQUESTED" + (openSection == null ? string.Empty : " section"));
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Single-instance activation request write failed", ex);
        }

        // The first instance always stays alive. A secondary launch only signals it
        // to come to the foreground and then exits; it never waits to steal the mutex.
        return false;
    }
}
