using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void SettingSyncSmokeAssert(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("SETTING_SYNC_SMOKE_FAILED: " + scenario);
    }

    private static void CheckSettingSyncDefinitionCases()
    {
        // 1. Catalog integration and six distinct groups retain the existing ID.
        var definition = SettingSyncOff();
        SettingSyncSmokeAssert(definition.Id == SettingSyncTweakId &&
               definition.Section == "privacy" &&
               !definition.Recommended &&
               !definition.RequiresAdmin &&
               definition.RevertAsync is not null &&
               definition.RevertMode == "Explicit" &&
               SettingSyncGroups.Length == 6 &&
               SettingSyncGroups.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 6,
               "catalog wiring");
    }

    private sealed class SettingSyncSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int WritesBeforeBackupFailure { get; set; }
        internal int[] All { get; set; } = new[] { 0, 1, 2, 3, 4, 5 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static SettingSyncSmokeState CreateSettingSyncSmokeState()
    {
        var state = new SettingSyncSmokeState();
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
        state.Restore = (index, token) =>
        {
            SettingSyncSmokeAssert(!token.IsCancellationRequested, "rollback was cancelled");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunSettingSyncMutationCasesAsync(SettingSyncSmokeState state)
    {
        // 2. Successful enable: one batch state.Capture, one batch mutation.
        await ExecuteSettingSyncMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        SettingSyncSmokeAssert(state.Captures == 1 && state.Writes == 1 && state.Restored.Count == 0, "enable");

        // 3. OFF: state.Restore state.All originals and never recapture or write defaults.
        await ExecuteSettingSyncMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        SettingSyncSmokeAssert(state.Captures == 1 && state.Writes == 1 && state.Restored.SequenceEqual(state.All), "disable");
        state.Restored.Clear();

        // 4. Any partial write must state.Restore state.All six originals.
        bool failedWrite = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture,
                _ => throw new IOException("injected fourth registry write failed"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        SettingSyncSmokeAssert(failedWrite && state.Restored.SequenceEqual(state.All), "partial write rollback");
        state.Restored.Clear();

        // 5. Failed readback must also recover state.All groups.
        bool readbackFailure = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected registry readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readbackFailure = true; }
        SettingSyncSmokeAssert(readbackFailure && state.Restored.SequenceEqual(state.All), "readback rollback");
        state.Restored.Clear();
    }

    private static async Task RunSettingSyncFaultCasesAsync(SettingSyncSmokeState state)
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

