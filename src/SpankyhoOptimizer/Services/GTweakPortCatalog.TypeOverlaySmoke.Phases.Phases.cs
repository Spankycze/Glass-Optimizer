using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunTypeOverlayFaultCases36Async(TypeOverlaySmokeState state)
    {
        // 3. A fault before a successful backup is fail-closed.
        state.PriorWrites = state.Writes; state.PriorRestores = state.Restores;
        bool failedBackup = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true,
                _ => throw new IOException("injected backup failure"), state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedBackup = true; }
        TypeOverlaySmokeCheck(failedBackup && state.Writes == state.PriorWrites && state.Restores == state.PriorRestores, "backup failure");

        // 4. Failed ON write state.Restores original state.
        bool failedOn = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true, state.Capture,
                (_, _) => throw new IOException("injected ON write fault"), state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedOn = true; }
        TypeOverlaySmokeCheck(failedOn && state.Restores == 1, "ON recovery");

        // 5. Failed OFF write state.Restores original state.
        bool failedOff = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(false, state.Capture,
                (_, _) => throw new IOException("injected OFF write fault"), state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedOff = true; }
        TypeOverlaySmokeCheck(failedOff && state.Restores == 2, "OFF recovery");

        // 6. Failed verification is treated as a partial write.
        bool badReadback = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true, state.Capture,
                (_, _) => throw new InvalidDataException("injected readback mismatch"), state.Restore,
                CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        TypeOverlaySmokeCheck(badReadback && state.Restores == 3, "readback recovery");
    }

    private static async Task RunTypeOverlayFaultCases710Async(TypeOverlaySmokeState state)
    {
        // 7. Cancellation after a write must not cancel recovery.
        using var cts = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true, state.Capture,
                (_, _) =>
                {
                    cts.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, cts.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        TypeOverlaySmokeCheck(cancelled && state.Restores == 4, "cancel recovery");

        // 8. A missing original backup must not be reported as success.
        bool missingOriginal = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true, state.Capture,
                (_, _) => throw new IOException("injected write fault"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingOriginal = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is InvalidOperationException;
        }
        TypeOverlaySmokeCheck(missingOriginal, "missing backup");

        // 9. A thrown recovery error must preserve both failure causes.
        bool compoundFailure = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(false, state.Capture,
                (_, _) => throw new InvalidDataException("injected verification fault"),
                _ => Task.FromException<bool>(new IOException("injected restore fault")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compoundFailure = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is IOException;
        }
        TypeOverlaySmokeCheck(compoundFailure, "compound failure");

        // 10. A pre-cancelled request cannot state.Capture, write, or state.Restore.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int savedBackups = state.Backups, savedWrites = state.Writes, savedRestores = state.Restores;
        bool preCancelCaught = false;
        try
        {
            await ExecuteTypeOverlayMutationAsync(true, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelCaught = true; }
        TypeOverlaySmokeCheck(preCancelCaught && state.Backups == savedBackups &&
               state.Writes == savedWrites && state.Restores == savedRestores, "pre-cancel");
    }
}

