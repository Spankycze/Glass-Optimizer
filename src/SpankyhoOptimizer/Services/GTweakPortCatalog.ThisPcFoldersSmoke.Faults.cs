using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunThisPcFaultCasesAsync(ThisPcFoldersSmokeState state)
    {
        // 11. Missing receipt on OFF never creates a guessed folder.
        bool failedOff = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(false, state.Capture, state.Remove,
                _ => throw new InvalidOperationException("simulated missing original"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { failedOff = true; }
        ThisPcFoldersSmokeAssert(failedOff && state.Removals == state.RemovalsBefore, "legacy OFF fail closed");

        // 12. Mutation and rollback exceptions remain visible together.
        bool combined = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated deletion fault"),
                _ => throw new UnauthorizedAccessException("simulated restore fault"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        ThisPcFoldersSmokeAssert(combined, "compound failure");

        // 13. Cancellation after a simulated delete still attempts uncancelled recovery.
        using var cancelled = new CancellationTokenSource();
        bool cancelledWrite = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(true, state.Capture,
                _ =>
                {
                    cancelled.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, cancelled.Token);
        }
        catch (OperationCanceledException) { cancelledWrite = true; }
        ThisPcFoldersSmokeAssert(cancelledWrite && state.Restores == 3, "post-delete cancellation recovery");

        // 14. Pre-cancelled ON does not touch any saved state.
        using var beforeStart = new CancellationTokenSource();
        beforeStart.Cancel();
        int captureBefore = state.Captured, restoredBefore = state.Restores;
        bool preOn = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(
                true, state.Capture, state.Remove, state.Restore, beforeStart.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        ThisPcFoldersSmokeAssert(preOn && state.Captured == captureBefore &&
               state.Removals == state.RemovalsBefore && state.Restores == restoredBefore,
               "pre-cancelled ON");

        // 15. Pre-cancelled OFF does not create missing entries.
        bool preOff = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(
                false, state.Capture, state.Remove, state.Restore, beforeStart.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ThisPcFoldersSmokeAssert(preOff && state.Restores == restoredBefore, "pre-cancelled OFF");

        // 16. Cancellation after state.Capture but before deletion must not state.Remove entries.
        using var duringCapture = new CancellationTokenSource();
        bool cancelledCapture = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(true,
                _ =>
                {
                    duringCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Remove, state.Restore, duringCapture.Token);
        }
        catch (OperationCanceledException) { cancelledCapture = true; }
        ThisPcFoldersSmokeAssert(cancelledCapture && state.Removals == state.RemovalsBefore, "cancelled capture");
    }
}

