using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task<int> RunRealtekIdleFaultCases58Async(RealtekIdleSmokeState state)
    {
        // 5. Backup failure stops before the very first write.
        int priorApplies = state.Applies, priorRestores = state.Restored.Count;
        bool backupFault = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true,
                _ => throw new IOException("backup file not writable"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        RealtekIdleSmokeRequire(backupFault && priorApplies == state.Applies && priorRestores == state.Restored.Count,
            "backup persist failed closed");

        // 6. OFF attempts state.All 3 originals even when first fails and second missing.
        bool independent = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Restored.Add(i);
                if (i == 0) throw new IOException("first restore failed");
                return Task.FromResult(i != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { independent = ex.InnerExceptions.Count == 2; }
        RealtekIdleSmokeRequire(independent && state.Restored.SequenceEqual(state.All), "independent restoration");
        state.Restored.Clear();

        // 7. A cancellation after the first simulated write still restores state.All.
        using var mid = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture, _ =>
            {
                mid.Cancel();
                return Task.CompletedTask;
            }, state.Restore, mid.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        RealtekIdleSmokeRequire(cancelled && state.Restored.SequenceEqual(state.All), "cancellation rollback");
        state.Restored.Clear();

        // 8. Failure during enable with missing backup surfaces both failures.
        bool missingOriginal = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new IOException("write failed"),
                (i, _) => Task.FromResult(i != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingOriginal = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RealtekIdleSmokeRequire(missingOriginal, "missing original surfaced");
        return priorApplies;
    }

    private static async Task RunRealtekIdleFaultCases911Async(RealtekIdleSmokeState state, int priorApplies)
    {
        // 9. Rollback exception is retained alongside original write error.
        bool compounded = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("binary mismatch"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new IOException("restore fault"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compounded = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RealtekIdleSmokeRequire(compounded, "compound errors");

        // 10. Pre-cancelled enable cannot state.Capture or state.Apply changes.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int previousCaptures = state.Backups;
        bool preCancel = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancel = true; }
        RealtekIdleSmokeRequire(preCancel && state.Backups == previousCaptures && state.Applies == priorApplies,
            "pre-cancel enable");

        // 11. Pre-cancelled OFF cannot state.Restore or mutate Windows.
        bool preCancelOff = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(false, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelOff = true; }
        RealtekIdleSmokeRequire(preCancelOff && state.Restored.Count == 0, "pre-cancel OFF");
    }
}

