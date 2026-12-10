using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunCabcFaultCases69Async(CabcSmokeState state)
    {
        // 6. Backup persistence failure prevents any mutation.
        state.PreviousWrites = state.Writes;
        bool backupError = false;
        try
        {
            await ExecuteCabcMutationAsync(true,
                _ => throw new IOException("injected backup failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupError = true; }
        CabcSmokeEnsure(backupError && state.Writes == state.PreviousWrites && state.Restores.Count == 0,
            "backup failure");

        // 7. Restore failure must never suppress attempts to state.Restore later keys.
        bool restoreError = false;
        try
        {
            await ExecuteCabcMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Restores.Add(i);
                if (i == 0) throw new IOException("injected restore failure");
                return Task.FromResult(false);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { restoreError = ex.InnerExceptions.Count == 2; }
        CabcSmokeEnsure(restoreError && state.Restores.SequenceEqual(state.Both), "independent restores");
        state.Restores.Clear();

        // 8. Cancellation after a partial write triggers uncancelled rollback.
        using var cancelled = new CancellationTokenSource();
        bool cancellation = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture, _ =>
            {
                cancelled.Cancel();
                return Task.CompletedTask;
            }, state.Restore, cancelled.Token);
        }
        catch (OperationCanceledException) { cancellation = true; }
        CabcSmokeEnsure(cancellation && state.Restores.SequenceEqual(state.Both), "cancelled rollback");
        state.Restores.Clear();

        // 9. Missing backup returns compound failure with the original error.
        bool missingOriginal = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture,
                _ => throw new IOException("injected write error"),
                (i, _) => Task.FromResult(i != 1), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingOriginal = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        CabcSmokeEnsure(missingOriginal, "missing original detected");
    }

    private static async Task RunCabcFaultCases1012Async(CabcSmokeState state)
    {
        // 10. Both thrown errors are retained.
        bool bothExceptions = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected verification failure"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new IOException("injected restore error"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            bothExceptions = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        CabcSmokeEnsure(bothExceptions, "compound exception reporting");

        // 11. Pre-cancelled ON does not state.Capture or modify anything.
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        int previousCaptures = state.Captures;
        bool preCancelled = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        CabcSmokeEnsure(preCancelled && state.Captures == previousCaptures && state.Writes == state.PreviousWrites,
            "pre-cancelled enable");

        // 12. Pre-cancelled OFF must not state.Restore any saved original.
        preCancelled = false;
        try
        {
            await ExecuteCabcMutationAsync(false, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        CabcSmokeEnsure(preCancelled && state.Restores.Count == 0, "pre-cancelled disable");
    }
}

