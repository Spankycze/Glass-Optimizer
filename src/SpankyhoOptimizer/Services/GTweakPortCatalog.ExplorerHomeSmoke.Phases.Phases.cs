using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunExplorerHomeFaultCasesAsyncPhase(ExplorerHomeSmokeState state, bool bothFailed)
    {
        ExplorerHomeSmokeCheck(bothFailed, "combined mutation and restore errors");

        // 13. Post-state.Write cancellation always state.Restores using a fresh token.
        using var cancellation = new CancellationTokenSource();
        bool cancelledAfterWrite = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ =>
                {
                    cancellation.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, cancellation.Token);
        }
        catch (OperationCanceledException) { cancelledAfterWrite = true; }
        ExplorerHomeSmokeCheck(cancelledAfterWrite && state.Restores == 4, "cancelled mutation restore");

        // 14-15. Pre-cancelled ON/OFF must not touch anything.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int beforeSave = state.Saves, beforeRestore = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture, state.Write, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        ExplorerHomeSmokeCheck(preOn && state.Saves == beforeSave &&
              state.Writes == state.BeforeWrite && state.Restores == beforeRestore, "pre-cancel ON");
        try
        {
            await ExecuteExplorerHomeMutationAsync(false, state.Capture, state.Write, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ExplorerHomeSmokeCheck(preOff && state.Restores == beforeRestore, "pre-cancel OFF");

        // 16. Cancellation after state.Capture but before state.Write doesn't mutate.
        using var afterCapture = new CancellationTokenSource();
        bool cancelledCapture = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true,
                _ =>
                {
                    afterCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Write, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelledCapture = true; }
        ExplorerHomeSmokeCheck(cancelledCapture && state.Writes == state.BeforeWrite &&
              state.Restores == beforeRestore, "cancel before write");
    }
}
