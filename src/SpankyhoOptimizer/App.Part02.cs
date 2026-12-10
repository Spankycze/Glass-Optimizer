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
        var (launchHandled, runtimeReadyProbe, windowActivatedMs) = await LaunchNormalStartupPhaseAAsync(cli, smokeMode);
        if (launchHandled) return;
        if (await LaunchSmokeStartupPhaseBAsync(cli, smokeMode, startupCorrelationId, windowActivatedMs)) return;
        await LaunchReadinessPhaseCAsync(cli, runtimeReadyProbe, startupCorrelationId, windowActivatedMs);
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
