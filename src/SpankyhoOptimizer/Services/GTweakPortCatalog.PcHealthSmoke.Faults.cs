using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunPcHealthFaultCasesAsync(PcHealthSmokeState state)
    {
        // 16. Capture persistence failure prevents any registry modification.
        int writesBefore = state.Writes;
        bool failed = false;
        try
        {
            await ExecutePcHealthMutationAsync(true,
                _ => throw new IOException("backup storage not writable"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { failed = true; }
        PcHealthSmokeCheck(failed && state.Writes == writesBefore, "failed backup no write");

        // 17. OFF without a trustworthy original must not guess DWORD=0.
        failed = false;
        try
        {
            await ExecutePcHealthMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("missing original receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { failed = true; }
        PcHealthSmokeCheck(failed && state.Writes == writesBefore, "missing original fails closed");

        // 18. An incomplete registry write triggers rollback.
        state.Actual = 0; state.Initial = null; state.BackedUp = false;
        failed = false;
        try
        {
            await ExecutePcHealthMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Actual = 1;
                    throw new IOException("injected write fault");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { failed = true; }
        PcHealthSmokeCheck(failed && state.Actual == 0, "partial write rollback");

        // 19. Wrong DWORD kind/value readback also triggers rollback.
        state.Actual = 0; state.Initial = null; state.BackedUp = false;
        failed = false;
        try
        {
            await ExecutePcHealthMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Actual = 1;
                    throw new InvalidDataException("wrong readback");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { failed = true; }
        PcHealthSmokeCheck(failed && state.Actual == 0, "readback rollback");

        // 20. Mutation error + rollback error are reported together.
        bool bothFailed = false;
        try
        {
            await ExecutePcHealthMutationAsync(true, state.Capture,
                _ => throw new IOException("mutation failed"),
                _ => throw new UnauthorizedAccessException("restore rejected"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            bothFailed = ex.InnerExceptions.Count == 2 &&
                         ex.InnerExceptions[0] is IOException &&
                         ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        PcHealthSmokeCheck(bothFailed, "compound errors");

        // 21. Post-write cancellation state.Restores with uncancelled token.
        state.Actual = 0; state.Initial = null; state.BackedUp = false;
        using var post = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecutePcHealthMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Actual = 1;
                    post.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, post.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        PcHealthSmokeCheck(cancelled && state.Actual == 0, "post-write cancellation");

        // 22-23. Pre-cancelled ON/OFF and mid-state.Capture cancellation do not write.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int oldWrites = state.Writes, oldCaptures = state.Captures, oldRestores = state.Restores;
        bool preOn = false, preOff = false;
        try { await ExecutePcHealthMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOn = true; }
        try { await ExecutePcHealthMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOff = true; }
        PcHealthSmokeCheck(preOn && preOff && state.Writes == oldWrites &&
              state.Captures == oldCaptures && state.Restores == oldRestores, "pre-cancelled");
        using var captureCancelled = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecutePcHealthMutationAsync(true, _ =>
            {
                captureCancelled.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, captureCancelled.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        PcHealthSmokeCheck(cancelled && state.Writes == oldWrites, "mid-capture cancellation");
    }
}

