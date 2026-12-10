using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunStoreFaultCasesAsync(StoreUpdatesSmokeState state)
    {
        // 17. Cannot enable if durable first-original capture fails.
        state.WritesBefore = state.WriteCount;
        state.Fault = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true,
                _ => throw new IOException("failed to persist original policy"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Fault = true; }
        StoreUpdatesSmokeCheck(state.Fault && state.WriteCount == state.WritesBefore, "backup failure blocks mutation");

        // 18. Without a receipt OFF refuses to invent original policy.
        state.Fault = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("original record missing"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Fault = true; }
        StoreUpdatesSmokeCheck(state.Fault && state.WriteCount == state.WritesBefore, "unknown original fails closed");

        // 19. Mutation error after a partial write triggers rollback.
        state.Current = 4; state.OriginalValue = null; state.OriginalStored = false;
        state.Fault = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    throw new IOException("simulated policy write failure");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Fault = true; }
        StoreUpdatesSmokeCheck(state.Fault && state.Current == 4, "partial write rolled back");

        // 20. An invalid readback also rolls back.
        state.Current = 4; state.OriginalValue = null; state.OriginalStored = false;
        state.Fault = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    throw new InvalidDataException("simulated DWORD type mismatch");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Fault = true; }
        StoreUpdatesSmokeCheck(state.Fault && state.Current == 4, "readback mismatch rolled back");

        // 21. Preserve both primary failure and rollback fault.
        bool combined = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true, state.Capture,
                _ => throw new IOException("policy failure"),
                _ => throw new UnauthorizedAccessException("rollback denied"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        StoreUpdatesSmokeCheck(combined, "compound failure");

        // 22. Cancellation AFTER changing a value must state.Restore it without
        // propagating the cancelled token into rollback.
        state.Current = 4; state.OriginalValue = null; state.OriginalStored = false;
        using var post = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    post.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, post.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        StoreUpdatesSmokeCheck(cancelled && state.Current == 4, "post-write cancellation rollback");

        // 23-24. Already-cancelled ON/OFF cannot state.Capture, mutate or state.Restore.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int capturedBefore = state.CaptureCount, changedBefore = state.WriteCount,
            restoredBefore = state.RestoreCount;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteStoreUpdatesMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        StoreUpdatesSmokeCheck(preOn && preOff && state.CaptureCount == capturedBefore &&
              state.WriteCount == changedBefore && state.RestoreCount == restoredBefore,
              "pre-cancelled requests");

        // 25. Cancellation after state.Capture but before state.Apply prevents writing.
        using var during = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteStoreUpdatesMutationAsync(true,
                _ =>
                {
                    during.Cancel();
                    return Task.CompletedTask;
                }, state.Apply, state.Restore, during.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        StoreUpdatesSmokeCheck(cancelled && state.WriteCount == changedBefore, "cancel after capture");
    }
}

