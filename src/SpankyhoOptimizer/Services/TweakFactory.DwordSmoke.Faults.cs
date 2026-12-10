using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakFactory
{

    private static async Task RunDwordFaultCasesAsync(DwordSmokeState state)
    {
        // 10. A state.Failed capture prevents the first registry write.
        state.Failed = false;
        try
        {
            await ExecuteDwordMutationAsync(true,
                _ => throw new IOException("durable backup unavailable"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        DwordSmokeCheck(state.Failed && state.WriteCount == state.BeforeWrites, "failed backup prevents write");

        // 11. Partial mutation triggers rollback of the same state.Original.
        state.Current = 7; state.Original = null; state.HasOriginal = false;
        state.Failed = false;
        try
        {
            await ExecuteDwordMutationAsync(true, state.Capture, _ =>
            {
                state.Current = 0;
                throw new IOException("simulated partial write");
            }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        DwordSmokeCheck(state.Failed && state.Current == 7, "partial write rollback");

        // 12. Readback mismatch must also roll back.
        state.Current = 7; state.Original = null; state.HasOriginal = false;
        state.Failed = false;
        try
        {
            await ExecuteDwordMutationAsync(true, state.Capture, _ =>
            {
                state.Current = 0;
                throw new InvalidDataException("simulated wrong DWORD kind");
            }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        DwordSmokeCheck(state.Failed && state.Current == 7, "readback mismatch rollback");

        // 13. If rollback finds no backup, report both state.Original and recovery.
        bool compound = false;
        try
        {
            await ExecuteDwordMutationAsync(true, state.Capture,
                _ => throw new IOException("failed write"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is InvalidOperationException;
        }
        DwordSmokeCheck(compound, "backup missing during rollback");

        // 14. If rollback itself throws, both failures survive.
        compound = false;
        try
        {
            await ExecuteDwordMutationAsync(true, state.Capture,
                _ => throw new IOException("primary failure"),
                _ => throw new UnauthorizedAccessException("rollback failed"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        DwordSmokeCheck(compound, "compound mutation and rollback");

        // 15. OFF state.Restore itself throwing is never treated as success.
        state.Failed = false;
        try
        {
            await ExecuteDwordMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidDataException("corrupted backup"),
                CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        DwordSmokeCheck(state.Failed, "corrupt original fails closed");

        // 16. A successfully applied write followed by cancellation rolls back.
        state.Current = 7; state.Original = null; state.HasOriginal = false;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteDwordMutationAsync(true, state.Capture, _ =>
            {
                state.Current = 0;
                afterWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        DwordSmokeCheck(cancelled && state.Current == 7, "post-write cancellation rollback");

        // 17-18. Pre-cancelled ON/OFF perform no action.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int beforeCaptures = state.CaptureCount, beforeRestores = state.RestoreCount;
        bool preOn = false, preOff = false;
        try { await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOn = true; }
        try { await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOff = true; }
        DwordSmokeCheck(preOn && preOff && state.CaptureCount == beforeCaptures &&
              state.WriteCount == state.BeforeWrites && state.RestoreCount == beforeRestores,
              "pre-cancelled actions");

        // 19. Cancellation after state.Capture but before application writes nothing.
        using var afterCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteDwordMutationAsync(true, _ =>
            {
                afterCapture.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        DwordSmokeCheck(cancelled && state.WriteCount == state.BeforeWrites, "capture cancellation");
    }
}

