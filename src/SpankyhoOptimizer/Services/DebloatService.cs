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

public static partial class DebloatService
{
    public static async Task<DebloatResult> RemoveAsync(InstalledAppInfo app, CancellationToken token = default, bool allUsers = false)
    {
        // An already cancelled batch must not even create a Started journal
        // entry or contact a privileged worker for the next package.
        var (earlyHandled, earlyResult, id, started, removalScope, removeState) = await DebloatRemoveSetupPhase(app, token, allUsers);
        if (earlyHandled) return earlyResult!;
        try
        {
            return await DebloatRemoveTryPhaseAsync(app, token, allUsers, id, started, removalScope, removeState);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !removeState.ReadbackPending)
        {
            started.Stop();
            // Cancelling while the worker is still working does not recall the
            // dispatched removal; the list cache has to stop vouching for it.
            if (removeState.WorkerPending)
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
        catch (Exception unknownError) when (removeState.WorkerPending || removeState.ReadbackPending)
        {
            started.Stop();
            // A missing/invalid worker acknowledgement (including IPC
            // timeout) is not proof that a privileged mutation never ran.
            // Likewise, failed read-back cannot prove the resulting state.
            // The package list may already be a lie, so drop the cache exactly
            // like the restore path does after its dispatch.
            InstalledAppService.InvalidateCache();
            string phase = removeState.WorkerPending ? "odpověď workeru" : "kontrola po odebrání";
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

}
