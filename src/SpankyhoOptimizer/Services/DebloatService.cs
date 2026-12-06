using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record DebloatResult(InstalledAppInfo App, bool Success, string Message, TimeSpan Duration,
    bool Unverified = false)
{
    // Successful package read-back must remain distinguishable from a failed
    // final audit write without changing existing positional call sites.
    public bool AuditWarning { get; init; }
}

public static class DebloatService
{
    public static async Task<DebloatResult> RemoveAsync(InstalledAppInfo app, CancellationToken token = default, bool allUsers = false)
    {
        // An already cancelled batch must not even create a Started journal
        // entry or contact a privileged worker for the next package.
        token.ThrowIfCancellationRequested();
        if (app.Protected || app.Risk == DebloatRisk.Protected ||
            InstalledAppService.IsProtectedPackageName(app.PackageName))
            return new DebloatResult(app, false, "Balík je chráněný a Debloater ho neodebere.", TimeSpan.Zero);
        if (string.IsNullOrWhiteSpace(app.PackageName) ||
            string.IsNullOrWhiteSpace(app.PackageFullName) ||
            !app.PackageFullName.StartsWith(app.PackageName + "_", StringComparison.OrdinalIgnoreCase))
            return new DebloatResult(app, false, "Identita balíčku není platná; odebrání zablokováno.", TimeSpan.Zero);

        string id = ErrorService.NewCorrelationId();
        var started = System.Diagnostics.Stopwatch.StartNew();
        string removalScope = allUsers ? "všichni uživatelé" : "aktuální uživatel";
        bool readbackPending = false;
        bool workerPending = false;
        await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName, "Started",
            $"{app.DisplayName}; rozsah: {removalScope}", token);
        try
        {
            string workerPayload = WorkerPayloads.Encode(new DebloatPackageRequest(app.PackageFullName, allUsers));
            workerPending = true;
            WorkerAck acknowledgement = await WorkerClientService.RunAsync<WorkerAck>("debloat-remove",
                workerPayload, TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
            if (!acknowledgement.Ok)
                throw new InvalidOperationException("Privilegovaný worker nepotvrdil dokončení odebrání.");
            workerPending = false;
            // The acknowledged mutation is uncertain until both cache
            // invalidation and installed-package read-back have completed.
            readbackPending = true;
            InstalledAppService.InvalidateCache();
            // The worker already acknowledged completion. Finish a bounded
            // read-back even if the user cancels the remaining batch now.
            // Otherwise a late Cancel would erase a verifiable result.
            // Bound both the UI wait and cooperative enumeration work. This
            // cancellation is internal to read-back, never the user's late
            // cancellation of remaining batch operations.
            using var readbackDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            bool stillInstalled = await InstalledAppService.IsPackageInstalledAsync(
                app.PackageFullName, readbackDeadline.Token, allUsers)
                .WaitAsync(readbackDeadline.Token);
            readbackPending = false;
            if (stillInstalled)
                throw new InvalidOperationException(allUsers
                    ? "Read-back stále vidí balíček alespoň u jednoho uživatele."
                    : "Read-back stále vidí balíček u aktuálního uživatele.");
            // Only the reversible post-removal step runs here: the one policy that
            // stops Windows from re-offering the shell experiences, recorded in the
            // registry backup store so Centrum obnovy can return it. Anything this
            // app could not undo from its own record still does not belong to the
            // removal path. A failure of this step must never turn a verified
            // removal into a failed one, so it is reported in the verdict.
            string? reofferNote = null;
            Exception? reofferError = null;
            try
            {
                reofferNote = await GTweakDebloatPostCleanupService
                    .ApplyAsync(app, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception cleanupEx)
            {
                reofferError = cleanupEx;
                LogService.Error("debloat",
                    $"Re-offer block failed {app.PackageFullName} id={id}", cleanupEx);
            }
            string reofferPhrase = reofferError is not null
                ? "Opakované nabízení widgetů se nepodařilo zablokovat: " + reofferError.Message
                : reofferNote ?? "Další nastavení Windows beze změny";
            started.Stop();
            try
            {
                // Once removal and read-back succeeded, an audit I/O failure
                // must not report a successfully removed app as "not removed".
                await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName, "Verified",
                    FormattableString.Invariant($"{started.Elapsed.TotalSeconds:0.0}s; rozsah: {removalScope}"), CancellationToken.None);
                if (reofferError is not null || reofferNote is not null)
                {
                    await OperationJournalService.WriteAsync(id, "debloat", "reoffer-block",
                        app.PackageFullName, reofferError is null ? "Verified" : "Failed",
                        reofferPhrase, CancellationToken.None);
                }
            }
            catch (Exception auditEx)
            {
                LogService.Error("debloat", $"Verified removal audit failed {app.PackageFullName} id={id}", auditEx);
                return new DebloatResult(app, true,
                    $"Balíček odebrán a ověřen; POZOR: nepodařilo se dokončit auditní záznam. {reofferPhrase}.",
                    started.Elapsed)
                { AuditWarning = true };
            }
            return new DebloatResult(app, true,
                $"Balíček odebrán a ověřen. {reofferPhrase}.", started.Elapsed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !readbackPending)
        {
            started.Stop();
            // Cancelling while the worker is still working does not recall the
            // dispatched removal; the list cache has to stop vouching for it.
            if (workerPending)
                InstalledAppService.InvalidateCache();
            // Only cancellation before the acknowledged read-back phase is
            // an interrupted operation. An independent 15-second read-back
            // deadline must be journaled as Unverified, even when the user
            // also cancelled the remaining batch after worker ACK.
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName, "Interrupted",
                    $"Rozsah: {removalScope}; výsledek rozpracované operace neznámý.", CancellationToken.None);
            }
            catch (Exception auditEx) { LogService.Error("debloat", "Interrupted removal audit failed", auditEx); }
            throw;
        }
        catch (Exception unknownError) when (workerPending || readbackPending)
        {
            started.Stop();
            // A missing/invalid worker acknowledgement (including IPC
            // timeout) is not proof that a privileged mutation never ran.
            // Likewise, failed read-back cannot prove the resulting state.
            // The package list may already be a lie, so drop the cache exactly
            // like the restore path does after its dispatch.
            InstalledAppService.InvalidateCache();
            string phase = workerPending ? "odpověď workeru" : "kontrola po odebrání";
            LogService.Error("debloat", $"Unverified removal {app.PackageFullName} id={id}; phase={phase}", unknownError);
            try
            {
                await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName,
                    "Unverified", $"Rozsah: {removalScope}; {phase}: {unknownError.GetType().Name}.",
                    CancellationToken.None);
            }
            catch (Exception auditEx) { LogService.Error("debloat", "Unverified removal audit failed", auditEx); }
            return new DebloatResult(app, false,
                $"Výsledek odebrání není ověřen ({phase} selhala). Obnov seznam aplikací; neopakuj odebrání naslepo.",
                started.Elapsed, Unverified: true);
        }
        catch (Exception ex)
        {
            started.Stop();
            LogService.Error("debloat", $"Remove failed {app.PackageFullName} id={id}", ex);
            try { await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName, "Failed", ex.Message, CancellationToken.None); }
            catch (Exception journalEx) { LogService.Error("debloat", "Operation journal write failed after remove error", journalEx); }
            return new DebloatResult(app, false, ex.Message, started.Elapsed);
        }
    }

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
