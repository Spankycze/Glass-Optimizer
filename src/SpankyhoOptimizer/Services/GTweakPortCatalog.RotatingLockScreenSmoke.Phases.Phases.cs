using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunRotatingLockScreenFaultCasesAPhaseAsync(RotatingLockScreenSmokeState state)
    {
        // 5. Failed backup must prevent any Windows mutation or rollback.
        state.PreviousWrites = state.Writes; state.PreviousRestores = state.Recovered.Count;
        bool backupFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true,
                _ => throw new IOException("injected backup persistence failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        RotatingLockScreenSmokeEnsure(backupFault && state.Writes == state.PreviousWrites && state.Recovered.Count == state.PreviousRestores,
            "backup persistence fail closed");

        // 6. A failed state.Restore must not prevent restoring the remaining keys.
        bool restoreFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Recovered.Add(i);
                if (i == 0) throw new IOException("injected first restoration error");
                return Task.FromResult(i != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { restoreFault = ex.InnerExceptions.Count == 2; }
        RotatingLockScreenSmokeEnsure(restoreFault && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }),
            "independent restore failure");
        state.Recovered.Clear();

        // 7. A cancelled operation after a mutation still runs full rollback.
        using var afterMutation = new CancellationTokenSource();
        bool cancellation = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture, _ =>
            {
                afterMutation.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterMutation.Token);
        }
        catch (OperationCanceledException) { cancellation = true; }
        RotatingLockScreenSmokeEnsure(cancellation && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }), "cancellation rollback");
        state.Recovered.Clear();
    }

    private static async Task RunRotatingLockScreenFaultCasesBPhaseAsync(RotatingLockScreenSmokeState state)
    {
        // 8. Keep both original mutation failure and recovery failure.
        bool combinedFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture,
                _ => throw new IOException("injected write error"),
                (i, _) => Task.FromResult(i != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combinedFault = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RotatingLockScreenSmokeEnsure(combinedFault, "combined mutation and recovery failure");

        // 9. A pre-cancelled enable does not save or change anything.
        using var beforeStart = new CancellationTokenSource();
        beforeStart.Cancel();
        int originalCaptures = state.Captures, originalWrites = state.Writes;
        bool preCancelled = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture, state.Apply, state.Restore,
                beforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        RotatingLockScreenSmokeEnsure(preCancelled && state.Captures == originalCaptures &&
            state.Writes == originalWrites && state.Recovered.Count == 0, "pre-cancelled enable");

        // 10. Pre-cancelled disable must not touch stored originals.
        preCancelled = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(false, state.Capture, state.Apply, state.Restore,
                beforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        RotatingLockScreenSmokeEnsure(preCancelled && state.Recovered.Count == 0, "pre-cancelled disable");
    }
}

