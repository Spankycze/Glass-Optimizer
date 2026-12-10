using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void PointerPrecisionSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("POINTER_PRECISION_SMOKE_FAIL: " + scenario);
    }

    private static void CheckPointerPrecisionDefinitionCases()
    {
        var tweak = PointerPrecisionOff();
        PointerPrecisionSmokeCheck(tweak.Id == PointerPrecisionId && tweak.Section == "system" &&
            tweak.RevertAsync != null && !tweak.RequiresAdmin &&
            !tweak.Recommended && PointerPrecisionNames.Length == 3 &&
            PointerPrecisionNames.Distinct(StringComparer.Ordinal).Count() == 3,
            "catalog binding");
    }

    private sealed class PointerPrecisionSmokeState
    {
        internal int Captured { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int PreviousWrites { get; set; }
        internal int[] All { get; set; } = new[] { 0, 1, 2 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static PointerPrecisionSmokeState CreatePointerPrecisionSmokeState()
    {
        var state = new PointerPrecisionSmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = (index, token) =>
        {
            PointerPrecisionSmokeCheck(!token.IsCancellationRequested, "recovery used cancelled token");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunPointerPrecisionMutationCasesAsync(PointerPrecisionSmokeState state)
    {
        // 1: Enabling captures state.All originals before a single mutation.
        await ExecutePointerPrecisionMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PointerPrecisionSmokeCheck(state.Captured == 1 && state.Writes == 1 && state.Restored.Count == 0, "enable");

        // 2: Disabling restores state.All 3 saved original values without writing defaults.
        await ExecutePointerPrecisionMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PointerPrecisionSmokeCheck(state.Captured == 1 && state.Writes == 1 && state.Restored.SequenceEqual(state.All), "disable");
        state.Restored.Clear();

        // 3: Partial mutation must roll back every value.
        bool writeFailed = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture,
                _ => throw new IOException("injected partial write failure"), state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeFailed = true; }
        PointerPrecisionSmokeCheck(writeFailed && state.Restored.SequenceEqual(state.All), "partial write failure");
        state.Restored.Clear();

        // 4: A failed readback must also roll back.
        bool readbackFailed = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected verification failure"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readbackFailed = true; }
        PointerPrecisionSmokeCheck(readbackFailed && state.Restored.SequenceEqual(state.All), "readback failure");
        state.Restored.Clear();
    }

    private static async Task RunPointerPrecisionFaultCasesAsync(PointerPrecisionSmokeState state)
    {
        // 5: Backup failure cannot invoke any mutation.
        state.PreviousWrites = state.Writes;
        bool backupFailed = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true,
                _ => throw new IOException("injected backup failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFailed = true; }
        PointerPrecisionSmokeCheck(backupFailed && state.Writes == state.PreviousWrites && state.Restored.Count == 0,
            "backup failure is fail-closed");

        // 6: A broken state.Restore does not prevent attempts for later entries.
        bool restoreFailed = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Restored.Add(i);
                if (i == 0) throw new IOException("injected first restore failure");
                return Task.FromResult(i != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { restoreFailed = ex.InnerExceptions.Count == 2; }
        PointerPrecisionSmokeCheck(restoreFailed && state.Restored.SequenceEqual(state.All), "independent restores");
        state.Restored.Clear();

        // 7: Cancellation after a write must not cancel rollback.
        using var cancellation = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture, _ =>
            {
                cancellation.Cancel();
                return Task.CompletedTask;
            }, state.Restore, cancellation.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        PointerPrecisionSmokeCheck(cancelled && state.Restored.SequenceEqual(state.All), "cancellation recovery");
        state.Restored.Clear();

        // 8: Missing original is reported as a compound failure.
        bool missingOriginal = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture,
                _ => throw new IOException("injected write failure"),
                (i, _) => Task.FromResult(i != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingOriginal = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        PointerPrecisionSmokeCheck(missingOriginal, "missing original backup");

        // 9: Both thrown errors must remain observable.
        bool combined = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected readback failure"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new IOException("injected rollback failure"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        PointerPrecisionSmokeCheck(combined, "compound failure reporting");

        // 10: An already-cancelled request must not state.Capture or modify anything.
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        int previousCaptures = state.Captured;
        bool preCancelled = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(true, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        PointerPrecisionSmokeCheck(preCancelled && state.Captured == previousCaptures && state.Writes == state.PreviousWrites,
            "pre-cancellation");

        // 11: Already-cancelled disable must not access or change originals.
        preCancelled = false;
        try
        {
            await ExecutePointerPrecisionMutationAsync(false, state.Capture, state.Apply, state.Restore,
                alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        PointerPrecisionSmokeCheck(preCancelled && state.Restored.Count == 0, "pre-cancelled disable");
    }
}

