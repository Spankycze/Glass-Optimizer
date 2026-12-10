using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunClassicMenuFaultCasesAPhaseAsync(ClassicMenuSmokeState state)
    {
        // 11. Failed original state.Capture/receipt persistence prevents all state.Writes.
        state.PriorWrites = state.Writes;
        bool captureError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true,
                _ => throw new IOException("simulated receipt persistence failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureError = true; }
        ClassicMenuSmokeCheck(captureError && state.Writes == state.PriorWrites && state.Restores == 3, "capture fail-closed");

        // 12. Failed OFF restoration propagates without fallback deletion.
        bool restoreError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(false, state.Capture, state.Apply,
                _ => throw new UnauthorizedAccessException("simulated missing ownership"), CancellationToken.None);
        }
        catch (UnauthorizedAccessException) { restoreError = true; }
        ClassicMenuSmokeCheck(restoreError && state.Writes == state.PriorWrites, "unsafe delete prevented");
    }

    private static async Task RunClassicMenuFaultCasesBPhaseAsync(ClassicMenuSmokeState state)
    {
        // 13. Both original mutation and rollback errors are reported.
        bool compound = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated failed write"),
                _ => throw new InvalidDataException("simulated corrupted receipt"), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is InvalidDataException;
        }
        ClassicMenuSmokeCheck(compound, "compound failure");

        // 14. Cancellation after a write uses uncancelled rollback.
        using var midWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture, _ =>
            {
                midWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, midWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        ClassicMenuSmokeCheck(cancelled && state.Restores == 4, "cancelled write rollback");

        // 15. A pre-cancelled request must not touch state, ON or OFF.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int lastCaptures = state.Captures, lastRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteClassicMenuMutationAsync(false, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ClassicMenuSmokeCheck(preOn && preOff && state.Captures == lastCaptures &&
               state.Writes == state.PriorWrites && state.Restores == lastRestores, "pre-cancelled both");
    }
}

