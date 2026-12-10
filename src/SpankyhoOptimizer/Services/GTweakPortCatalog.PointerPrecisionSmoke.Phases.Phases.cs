using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunPointerPrecisionFaultCases58Async(PointerPrecisionSmokeState state)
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
    }

    private static async Task RunPointerPrecisionFaultCases911Async(PointerPrecisionSmokeState state)
    {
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

