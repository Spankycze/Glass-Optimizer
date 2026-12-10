using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunFilterKeysFaultCasesAAsync(FilterKeysSmokeState state)
    {
        // A failed backup must never start a mutation.
        state.WritesBeforeFailure = state.Writes;
        bool badBackup = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true,
                _ => throw new IOException("simulated backup storage error"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { badBackup = true; }
        FilterKeysSmokeCheck(badBackup && state.Writes == state.WritesBeforeFailure && state.Restores == 3, "failed backup");

        // Missing original on OFF is a hard failure, never a silent value delete.
        bool missingOriginal = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(false, state.Capture, state.Apply,
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (InvalidOperationException) { missingOriginal = true; }
        FilterKeysSmokeCheck(missingOriginal && state.Writes == state.WritesBeforeFailure, "missing backup off");

        // If rollback fails after a failed write, preserve BOTH errors.
        bool doubleError = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated write failure"),
                _ => Task.FromException<bool>(new UnauthorizedAccessException("simulated rollback error")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            doubleError = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        FilterKeysSmokeCheck(doubleError, "combined failure");

        // Missing backup after a failed write must remain observable.
        bool missingRollback = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated failed apply"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingRollback = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is InvalidOperationException;
        }
        FilterKeysSmokeCheck(missingRollback, "missing rollback backup");
    }

    private static async Task RunFilterKeysFaultCasesBAsync(FilterKeysSmokeState state)
    {
        // Cancellation after a write runs state.Restore using a new uncancelled token.
        using var cancellation = new CancellationTokenSource();
        bool wasCancelled = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture, _ =>
            {
                cancellation.Cancel();
                return Task.CompletedTask;
            }, state.Restore, cancellation.Token);
        }
        catch (OperationCanceledException) { wasCancelled = true; }
        FilterKeysSmokeCheck(wasCancelled && state.Restores == 4, "cancellation rollback");

        // Pre-cancelled ON must not state.Capture/write/state.Restore anything.
        using var cancelledBeforeStart = new CancellationTokenSource();
        cancelledBeforeStart.Cancel();
        int priorCaptures = state.Captures, priorRestores = state.Restores;
        bool preCancelOn = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture, state.Apply, state.Restore,
                cancelledBeforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelOn = true; }
        FilterKeysSmokeCheck(preCancelOn && state.Captures == priorCaptures &&
              state.Writes == state.WritesBeforeFailure && state.Restores == priorRestores, "pre-cancel ON");

        // Pre-cancelled OFF must not attempt to state.Restore.
        bool preCancelOff = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(false, state.Capture, state.Apply, state.Restore,
                cancelledBeforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelOff = true; }
        FilterKeysSmokeCheck(preCancelOff && state.Restores == priorRestores, "pre-cancel OFF");
    }
}

