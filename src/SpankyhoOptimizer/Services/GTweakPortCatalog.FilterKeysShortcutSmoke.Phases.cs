using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void FilterKeysSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("FILTER_KEYS_SHORTCUT_SMOKE: " + scenario);
    }

    private static void CheckFilterKeysDefinitionCases()
    {
        var tweak = StickyFilterShortcutsOff();
        FilterKeysSmokeCheck(tweak.Id == FilterKeysShortcutId &&
              tweak.Section == "ui" && !tweak.Recommended &&
              !tweak.RequiresAdmin && tweak.RevertAsync is not null &&
              tweak.RevertMode == "Explicit", "catalogue wiring");
    }

    private sealed class FilterKeysSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int WritesBeforeFailure { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static FilterKeysSmokeState CreateFilterKeysSmokeState()
    {
        var state = new FilterKeysSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            FilterKeysSmokeCheck(!token.IsCancellationRequested, "rollback cancelled");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunFilterKeysMutationCasesAsync(FilterKeysSmokeState state)
    {
        // Enable state.Captures once and state.Writes once, without an unnecessary state.Restore.
        await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        FilterKeysSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "successful enable");

        // Disable state.Restores the saved original, not a synthetic default or deletion.
        await ExecuteFilterKeysShortcutMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        FilterKeysSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "restore on disable");

        // An injected registry-write failure must state.Restore the saved original.
        bool failedWrite = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        FilterKeysSmokeCheck(failedWrite && state.Restores == 2, "failed write rollback");

        // Read-back mismatch follows the same rollback procedure.
        bool badReadback = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("simulated wrong registry value"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        FilterKeysSmokeCheck(badReadback && state.Restores == 3, "readback rollback");
    }

    private static async Task RunFilterKeysFaultCasesAsync(FilterKeysSmokeState state)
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

