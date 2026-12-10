using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunMultiStringFaultCasesAsync(MultiStringSmokeState state)
    {
        // 8. Cancellation after a state.Write triggers uncancelled full rollback.
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture, _ =>
            {
                afterWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        MultiStringSmokeCheck(cancelled && state.Restored.SequenceEqual(state.Both), "cancellation rollback");
        state.Restored.Clear();

        // 9. Missing backup after failed mutation surfaces state.Both causes.
        bool missingBackup = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture,
                _ => throw new IOException("injected write error"),
                (i, _) => Task.FromResult(i != 1), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingBackup = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        MultiStringSmokeCheck(missingBackup, "missing rollback backup");

        // 10. Thrown rollback failure retains original readback error.
        bool combined = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture,
                _ => throw new InvalidDataException("injected readback failure"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new UnauthorizedAccessException("injected restore exception"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        MultiStringSmokeCheck(combined, "combined exceptions");

        // 11. Pre-cancelled ON may not state.Capture or mutate Windows.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        state.OldBackups = state.Backups;
        bool preCancelledOn = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelledOn = true; }
        MultiStringSmokeCheck(preCancelledOn && state.Backups == state.OldBackups && state.Writes == state.OldWrites &&
              state.Restored.Count == 0, "pre-cancel ON");

        // 12. Pre-cancelled OFF may not change any original.
        bool preCancelledOff = false;
        try
        {
            await ExecuteMultiStringMutationAsync(false, 2, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelledOff = true; }
        MultiStringSmokeCheck(preCancelledOff && state.Restored.Count == 0, "pre-cancel OFF");

        // 13. Cancellation during backup state.Capture prevents mutation.
        using var duringCapture = new CancellationTokenSource();
        bool stoppedAfterCapture = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2,
                _ =>
                {
                    duringCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Write, state.Restore, duringCapture.Token);
        }
        catch (OperationCanceledException) { stoppedAfterCapture = true; }
        MultiStringSmokeCheck(stoppedAfterCapture && state.Writes == state.OldWrites && state.Restored.Count == 0,
              "cancel during capture");

        // 14. Invalid target count rejects before any I/O.
        bool invalidCount = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 0, state.Capture, state.Write, state.Restore, CancellationToken.None);
        }
        catch (ArgumentOutOfRangeException) { invalidCount = true; }
        MultiStringSmokeCheck(invalidCount && state.Writes == state.OldWrites && state.Backups == state.OldBackups,
              "invalid target count");
    }
}

