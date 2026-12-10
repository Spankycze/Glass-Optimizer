using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunLocationExtrasFaultCasesAsyncPhase(LocationExtrasSmokeState state, bool cancelled)
    {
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
