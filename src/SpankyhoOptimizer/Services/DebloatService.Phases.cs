using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class DebloatService
{

    private sealed class DebloatRemoveState
    {
        internal bool ReadbackPending { get; set; }
        internal bool WorkerPending { get; set; }
    }

    private static async Task<(bool Handled, DebloatResult? EarlyResult, string Id, System.Diagnostics.Stopwatch Started, string RemovalScope, DebloatRemoveState RemoveState)> DebloatRemoveSetupPhase(
        InstalledAppInfo app, CancellationToken token, bool allUsers)
    {
        var removeState = new DebloatRemoveState();
        token.ThrowIfCancellationRequested();
        if (app.Protected || app.Risk == DebloatRisk.Protected ||
            InstalledAppService.IsProtectedPackageName(app.PackageName))
            return (true, new DebloatResult(app, false, "Balík je chráněný a Debloater ho neodebere.", TimeSpan.Zero), string.Empty, null!, string.Empty, removeState);
        if (string.IsNullOrWhiteSpace(app.PackageName) ||
            string.IsNullOrWhiteSpace(app.PackageFullName) ||
            !app.PackageFullName.StartsWith(app.PackageName + "_", StringComparison.OrdinalIgnoreCase))
            return (true, new DebloatResult(app, false, "Identita balíčku není platná; odebrání zablokováno.", TimeSpan.Zero), string.Empty, null!, string.Empty, removeState);

        string id = ErrorService.NewCorrelationId();
        var started = System.Diagnostics.Stopwatch.StartNew();
        string removalScope = allUsers ? "všichni uživatelé" : "aktuální uživatel";
        await OperationJournalService.WriteAsync(id, "debloat", "remove", app.PackageFullName, "Started",
            $"{app.DisplayName}; rozsah: {removalScope}", token);
        return (false, null, id, started, removalScope, removeState);
    }

    private static async Task<DebloatResult> DebloatRemoveTryPhaseAsync(
        InstalledAppInfo app, CancellationToken token, bool allUsers, string id, System.Diagnostics.Stopwatch started, string removalScope, DebloatRemoveState removeState)
    {
        string workerPayload = WorkerPayloads.Encode(new DebloatPackageRequest(app.PackageFullName, allUsers));
        removeState.WorkerPending = true;
        WorkerAck acknowledgement = await WorkerClientService.RunAsync<WorkerAck>("debloat-remove",
            workerPayload, TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
        if (!acknowledgement.Ok)
            throw new InvalidOperationException("Privilegovaný worker nepotvrdil dokončení odebrání.");
        removeState.WorkerPending = false;
        // The acknowledged mutation is uncertain until both cache
        // invalidation and installed-package read-back have completed.
        removeState.ReadbackPending = true;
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
        removeState.ReadbackPending = false;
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
}

