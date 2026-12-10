using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class DebloatService
{
    // The undo half of RemoveAsync. A per-user removal leaves the package
    // staged, so re-registering it needs no download. Unlike removal, the
    // deployment state is fully observable here, so a lost or failed worker
    // answer is decided by the read-back instead of being reported as
    // unverifiable: only a read-back that cannot run leaves the verdict open.
    public static async Task<DebloatResult> RestoreAsync(
        string packageFullName, string? displayName, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        InstalledAppInfo app = InstalledAppService.RestoreTarget(packageFullName, displayName);
        if (app.Protected || app.Risk == DebloatRisk.Protected ||
            InstalledAppService.IsProtectedPackageName(app.PackageName))
            return new DebloatResult(app, false, "Balík je chráněný; Debloater ho neobnoví.", TimeSpan.Zero);
        if (string.IsNullOrWhiteSpace(app.PackageName) ||
            string.IsNullOrWhiteSpace(app.PackageFullName) ||
            !app.PackageFullName.StartsWith(app.PackageName + "_", StringComparison.OrdinalIgnoreCase))
            return new DebloatResult(app, false, "Identita balíčku není platná; obnovení zablokováno.", TimeSpan.Zero);

        string id = ErrorService.NewCorrelationId();
        var started = System.Diagnostics.Stopwatch.StartNew();
        bool workerPending = false;
        bool readbackPending = false;
        await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName, "Started",
            app.DisplayName, token);
        try
        {
            string workerPayload = WorkerPayloads.Encode(new DebloatRestoreRequest(app.PackageFullName));
            workerPending = true;
            Exception? workerError = null;
            try
            {
                WorkerAck acknowledgement = await WorkerClientService.RunAsync<WorkerAck>("debloat-restore",
                    workerPayload, TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
                if (!acknowledgement.Ok)
                    throw new InvalidOperationException("Privilegovaný worker nepotvrdil dokončení obnovení.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                workerError = ex;
            }
            workerPending = false;
            readbackPending = true;
            InstalledAppService.InvalidateCache();
            using var readbackDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            bool registered = await InstalledAppService.IsPackageInstalledAsync(
                    app.PackageFullName, readbackDeadline.Token)
                .WaitAsync(readbackDeadline.Token);
            readbackPending = false;
            started.Stop();
            if (workerError != null && registered)
                LogService.Error("debloat",
                    $"Restore reported a worker failure but the read-back sees the package {app.PackageFullName} id={id}",
                    workerError);
            if (!registered)
            {
                string reason = workerError?.Message ??
                    "Worker obnovení potvrdil, ale read-back balík stále nevidí.";
                try
                {
                    await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName,
                        "Failed", reason, CancellationToken.None);
                }
                catch (Exception journalEx)
                {
                    LogService.Error("debloat", "Operation journal write failed after restore error", journalEx);
                }
                return new DebloatResult(app, false, reason, started.Elapsed);
            }
            // Re-registering the package does not lift the policy that keeps
            // Windows from re-offering it, so the verdict says which half is
            // still held instead of promising nothing else changed.
            string restoredPhrase = await GTweakDebloatPostCleanupService
                .IsBlockedByOptimizerAsync(CancellationToken.None).ConfigureAwait(false)
                ? "Zásadu proti nabízení widgetů stále drží Optimizer; vrátí ji Centrum obnovy."
                : "Ostatní nastavení Windows beze změny.";
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName, "Verified",
                    FormattableString.Invariant($"{started.Elapsed.TotalSeconds:0.0}s"), CancellationToken.None);
            }
            catch (Exception auditEx)
            {
                LogService.Error("debloat", $"Verified restore audit failed {app.PackageFullName} id={id}", auditEx);
                return new DebloatResult(app, true,
                    "Balík obnoven a ověřen; POZOR: nepodařilo se dokončit auditní záznam.", started.Elapsed)
                { AuditWarning = true };
            }
            return new DebloatResult(app, true,
                $"Balík obnoven a ověřen. {restoredPhrase}", started.Elapsed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !readbackPending)
        {
            started.Stop();
            // A cancel during the worker call skips the post-dispatch
            // invalidation below; drop the cache for the same reason.
            if (workerPending)
                InstalledAppService.InvalidateCache();
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName,
                    "Interrupted", "Výsledek rozpracovaného obnovení neznámý.", CancellationToken.None);
            }
            catch (Exception auditEx) { LogService.Error("debloat", "Interrupted restore audit failed", auditEx); }
            throw;
        }
        catch (Exception unknownError) when (workerPending || readbackPending)
        {
            started.Stop();
            // Without a read-back the state after a privileged deployment
            // attempt is genuinely unknown, so this must not claim failure.
            string phase = workerPending ? "odpověď workeru" : "kontrola po obnovení";
            LogService.Error("debloat", $"Unverified restore {app.PackageFullName} id={id}; phase={phase}", unknownError);
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName,
                    "Unverified", $"{phase}: {unknownError.GetType().Name}.", CancellationToken.None);
            }
            catch (Exception auditEx) { LogService.Error("debloat", "Unverified restore audit failed", auditEx); }
            return new DebloatResult(app, false,
                $"Výsledek obnovení není ověřen ({phase} selhala). Obnov seznam aplikací; neopakuj akci naslepo.",
                started.Elapsed, Unverified: true);
        }
        catch (Exception ex)
        {
            started.Stop();
            LogService.Error("debloat", $"Restore failed {app.PackageFullName} id={id}", ex);
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "restore", app.PackageFullName,
                    "Failed", ex.Message, CancellationToken.None);
            }
            catch (Exception journalEx) { LogService.Error("debloat", "Operation journal write failed after restore error", journalEx); }
            return new DebloatResult(app, false, ex.Message, started.Elapsed);
        }
    }
}
