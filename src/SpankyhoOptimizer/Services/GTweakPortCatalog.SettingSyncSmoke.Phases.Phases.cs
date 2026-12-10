using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunSettingSyncFaultCasesAPhaseAsync(SettingSyncSmokeState state)
    {
        // 6. A partial/corrupt backup cannot start any state.Writes.
        state.WritesBeforeBackupFailure = state.Writes;
        bool backupFailure = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true,
                _ => throw new IOException("injected backup persistence failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFailure = true; }
        SettingSyncSmokeAssert(backupFailure && state.Writes == state.WritesBeforeBackupFailure &&
               state.Restored.Count == 0, "backup failure prevents write");

        // 7. Recover the remaining groups even if an early state.Restore throws
        // and the next one has no saved original.
        bool partialRestore = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(false, state.Capture, state.Apply, (index, _) =>
            {
                state.Restored.Add(index);
                if (index == 0) throw new IOException("injected restore write failed");
                return Task.FromResult(index != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { partialRestore = ex.InnerExceptions.Count == 2; }
        SettingSyncSmokeAssert(partialRestore && state.Restored.SequenceEqual(state.All), "independent restoration");
        state.Restored.Clear();

        // 8. Cancellation after partial state.Apply must not cancel rollback.
        using var cancelledMidWrite = new CancellationTokenSource();
        bool cancellationCaught = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture, _ =>
            {
                cancelledMidWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, cancelledMidWrite.Token);
        }
        catch (OperationCanceledException) { cancellationCaught = true; }
        SettingSyncSmokeAssert(cancellationCaught && state.Restored.SequenceEqual(state.All), "cancellation rollback");
        state.Restored.Clear();

        // 9. Mutation and rollback failures are both preserved.
        bool compoundFailure = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture,
                _ => throw new IOException("injected mutation error"),
                (index, _) => Task.FromResult(index != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compoundFailure = ex.InnerExceptions.Count == 2 &&
                              ex.InnerExceptions[0] is IOException &&
                              ex.InnerExceptions[1] is AggregateException;
        }
        SettingSyncSmokeAssert(compoundFailure, "combined error reporting");
    }

    private static async Task RunSettingSyncFaultCasesBPhaseAsync(SettingSyncSmokeState state)
    {
        // 10. Pre-cancelled ON must never state.Capture or modify the system.
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        int before = state.Captures;
        bool wasCancelled = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { wasCancelled = true; }
        SettingSyncSmokeAssert(wasCancelled && state.Captures == before && state.Writes == state.WritesBeforeBackupFailure &&
               state.Restored.Count == 0, "pre-cancelled enable");

        // 11. Pre-cancelled OFF must not alter the existing originals.
        wasCancelled = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(false, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { wasCancelled = true; }
        SettingSyncSmokeAssert(wasCancelled && state.Restored.Count == 0, "pre-cancelled disable");
    }
}

