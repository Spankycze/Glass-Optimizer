using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void LocationExtrasSmokeCheck(bool passed, string scenario)
    {
        if (!passed) throw new InvalidOperationException("LOCATION_EXTRAS_SMOKE_FAIL: " + scenario);
    }

    private static void CheckLocationExtrasDefinitionCases()
    {
        // 1. Existing catalog entry is wired to reversible original policy backup.
        var tweak = LocationProviderExtras();
        LocationExtrasSmokeCheck(tweak.Id == LocationExtrasId && tweak.Section == "privacy" &&
              !tweak.Recommended && tweak.RequiresAdmin &&
              tweak.RevertAsync is not null && tweak.RevertMode == "Explicit" &&
              LocationExtrasNames.Length == 2 &&
              LocationExtrasNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2,
              "catalog metadata");
    }

    private sealed class LocationExtrasSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int[] Both { get; set; } = new[] { 0, 1 };
        internal int PriorWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static LocationExtrasSmokeState CreateLocationExtrasSmokeState()
    {
        var state = new LocationExtrasSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = (index, token) =>
        {
            LocationExtrasSmokeCheck(!token.IsCancellationRequested, "rollback cancelled");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunLocationExtrasMutationCasesAsync(LocationExtrasSmokeState state)
    {
        // 2. ON stores originals and performs one state.Write operation.
        await ExecuteLocationExtrasMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        LocationExtrasSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restored.Count == 0, "enable");

        // 3. OFF restores state.Both without recapture or new state.Writes.
        await ExecuteLocationExtrasMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        LocationExtrasSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restored.SequenceEqual(state.Both), "disable");
        state.Restored.Clear();

        // 4. Partial registry state.Write failure must state.Restore state.Both originals.
        bool writeFault = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true, state.Capture,
                _ => throw new IOException("injected second value write fault"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeFault = true; }
        LocationExtrasSmokeCheck(writeFault && state.Restored.SequenceEqual(state.Both), "partial write");
        state.Restored.Clear();

        // 5. Bad DWORD kind or readback also requires restoring originals.
        bool readbackFault = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected DWORD readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readbackFault = true; }
        LocationExtrasSmokeCheck(readbackFault && state.Restored.SequenceEqual(state.Both), "bad readback");
        state.Restored.Clear();
    }

    private static async Task RunLocationExtrasFaultCasesAsync(LocationExtrasSmokeState state)
    {
        // 6. Backup persistence fault is fail-closed: never perform a state.Write.
        state.PriorWrites = state.Writes;
        bool captureFault = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true,
                _ => throw new IOException("injected backup write fault"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureFault = true; }
        LocationExtrasSmokeCheck(captureFault && state.Writes == state.PriorWrites && state.Restored.Count == 0, "failed backup");

        // 7. A state.Restore failure must not skip the second value.
        bool incompleteRestore = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(false, state.Capture, state.Write, (index, _) =>
            {
                state.Restored.Add(index);
                if (index == 0) throw new IOException("injected restore failure");
                return Task.FromResult(false);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { incompleteRestore = ex.InnerExceptions.Count == 2; }
        LocationExtrasSmokeCheck(incompleteRestore && state.Restored.SequenceEqual(state.Both), "independent restores");
        state.Restored.Clear();

        // 8. Cancellation after a state.Write always triggers uncancelled recovery.
        using var cancelledMidWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true, state.Capture, _ =>
            {
                cancelledMidWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, cancelledMidWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        LocationExtrasSmokeCheck(cancelled && state.Restored.SequenceEqual(state.Both), "cancellation rollback");
        state.Restored.Clear();

        // 9. Mutation error and missing backup state.Both surface together.
        bool combined = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry fault"),
                (index, _) => Task.FromResult(index != 1), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is AggregateException;
        }
        LocationExtrasSmokeCheck(combined, "combined errors");

        // 10. A pre-cancelled enable must not state.Capture or state.Write.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int priorCaptures = state.Captures;
        bool stopped = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(true, state.Capture, state.Write, state.Restore,
                preCancelled.Token);
        }
        catch (OperationCanceledException) { stopped = true; }
        LocationExtrasSmokeCheck(stopped && state.Captures == priorCaptures && state.Writes == state.PriorWrites,
            "pre-cancelled enable");

        // 11. A pre-cancelled disable must not touch either original.
        stopped = false;
        try
        {
            await ExecuteLocationExtrasMutationAsync(false, state.Capture, state.Write, state.Restore,
                preCancelled.Token);
        }
        catch (OperationCanceledException) { stopped = true; }
        LocationExtrasSmokeCheck(stopped && state.Restored.Count == 0, "pre-cancelled disable");
    }
}

