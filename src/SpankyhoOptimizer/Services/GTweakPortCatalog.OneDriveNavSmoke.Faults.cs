using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunOneDriveFaultCasesAsync(OneDriveNavSmokeState state)
    {
        // 13. OFF without ownership receipt may not replace original keys.
        bool failedOff = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("missing receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { failedOff = true; }
        OneDriveNavSmokeCheck(failedOff && state.Writes == state.OldWrites, "legacy missing receipt");

        // 14. Both original error and failed rollback remain visible.
        bool compound = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated mutation fault"),
                _ => throw new UnauthorizedAccessException("simulated rollback fault"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        OneDriveNavSmokeCheck(compound, "combined errors");

        // 15. Cancellation after mutation still state.Restores with uncancelled token.
        using var afterWrite = new CancellationTokenSource();
        bool cancelledAfterWrite = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true, state.Capture,
                _ =>
                {
                    afterWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelledAfterWrite = true; }
        OneDriveNavSmokeCheck(cancelledAfterWrite && state.Restores == 4, "cancelled write rollback");

        // 16-17. Already-cancelled ON/OFF do not touch originals or registry.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int oldCaptures = state.Captures, oldRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        OneDriveNavSmokeCheck(preOn && state.Captures == oldCaptures && state.Writes == state.OldWrites &&
            state.Restores == oldRestores, "pre-cancelled ON");
        try
        {
            await ExecuteOneDriveNavMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        OneDriveNavSmokeCheck(preOff && state.Restores == oldRestores, "pre-cancelled OFF");

        // 18. Cancellation during backup state.Capture prevents the first write.
        using var midCapture = new CancellationTokenSource();
        bool captureCancelled = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true,
                _ =>
                {
                    midCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Apply, state.Restore, midCapture.Token);
        }
        catch (OperationCanceledException) { captureCancelled = true; }
        OneDriveNavSmokeCheck(captureCancelled && state.Writes == state.OldWrites, "cancelled capture");

        // 19. Restore attempts both independent HKCU views even if the first
        // throws and the second is missing, reporting both failures.
        var indices = new List<int>();
        bool bothFailed = false;
        try
        {
            await RestoreOneDriveNavEntriesAsync((i, token) =>
            {
                OneDriveNavSmokeCheck(!token.IsCancellationRequested, "cancelled view restore");
                indices.Add(i);
                if (i == 0)
                    throw new IOException("simulated native-view restore fault");
                throw new InvalidOperationException("simulated WOW backup missing");
            });
        }
        catch (AggregateException ex) { bothFailed = ex.InnerExceptions.Count == 2; }
        OneDriveNavSmokeCheck(bothFailed && indices.SequenceEqual(new[] { 0, 1 }),
            "independent view restoration");
    }
}

