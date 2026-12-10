using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunStartLayoutFaultCasesAsync(StartLayoutSmokeState state)
    {
        // 8: Restore state.Both independently even if first throws and second is missing.
        bool partialRestore = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(false, state.Capture, state.Write,
                (i, _) =>
                {
                    state.Restores.Add(i);
                    if (i == 0) throw new IOException("injected HKCU restoration error");
                    return Task.FromResult(false);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { partialRestore = ex.InnerExceptions.Count == 2; }
        StartLayoutSmokeCheck(partialRestore && state.Restores.SequenceEqual(state.Both), "independent restores");
        state.Restores.Clear();

        // 9: Cancellation after HKCU mutation state.Restores state.Both, uncancelled.
        using var midMutation = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture, _ =>
            {
                midMutation.Cancel();
                return Task.CompletedTask;
            }, state.Restore, midMutation.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        StartLayoutSmokeCheck(cancelled && state.Restores.SequenceEqual(state.Both), "cancel after write");
        state.Restores.Clear();

        // 10: Both mutation and missing-backup errors are surfaced together.
        bool missing = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture,
                _ => throw new IOException("injected write error"),
                (i, _) => Task.FromResult(i == 0), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missing = ex.InnerExceptions.Count == 2 &&
                      ex.InnerExceptions[0] is IOException &&
                      ex.InnerExceptions[1] is AggregateException;
        }
        StartLayoutSmokeCheck(missing, "missing backup reporting");

        // 11: A thrown rollback failure preserves the mutation error.
        bool combined = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected verify failure"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new UnauthorizedAccessException("injected HKCU restore failure"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is InvalidDataException &&
                       ex.InnerExceptions[1] is AggregateException;
        }
        StartLayoutSmokeCheck(combined, "combined exceptions");

        // 12: Pre-cancelled ON never state.Writes/captures/state.Restores.
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        int oldSaved = state.Saved;
        bool preCancel = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture, state.Write, state.Restore, alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancel = true; }
        StartLayoutSmokeCheck(preCancel && state.Saved == oldSaved && state.Writes == state.OldWrites &&
              state.Restores.Count == 0, "pre-cancelled ON");

        // 13: Pre-cancelled OFF never state.Restores.
        preCancel = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(false, state.Capture, state.Write, state.Restore, alreadyCancelled.Token);
        }
        catch (OperationCanceledException) { preCancel = true; }
        StartLayoutSmokeCheck(preCancel && state.Restores.Count == 0, "pre-cancelled OFF");

        // 14: Cancellation immediately after backup cannot start mutation.
        using var afterCapture = new CancellationTokenSource();
        bool captureCancel = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, _ =>
            {
                afterCapture.Cancel();
                return Task.CompletedTask;
            }, state.Write, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { captureCancel = true; }
        StartLayoutSmokeCheck(captureCancel && state.Writes == state.OldWrites && state.Restores.Count == 0,
              "cancel during state.Capture");
    }
}

