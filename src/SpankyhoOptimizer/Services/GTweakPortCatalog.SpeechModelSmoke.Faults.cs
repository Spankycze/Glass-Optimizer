using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunSpeechFaultCasesAsync(SpeechModelSmokeState state)
    {
        // 18. A partially completed write attempts rollback.
        state.Current = 1; state.Recorded = false; state.Original = null;
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 0;
                    throw new IOException("write failed after mutation");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Current == 1, "partial registry write rollback");

        // 19. Readback kind/value mismatch attempts the same rollback.
        state.Current = 1; state.Recorded = false; state.Original = null;
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 0;
                    throw new InvalidDataException("wrong DWORD kind");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Current == 1, "readback rollback");

        // 20. Both primary and recovery errors are preserved.
        bool both = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, state.Capture,
                _ => throw new IOException("mutation error"),
                _ => throw new UnauthorizedAccessException("restore denied"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            both = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        SpeechModelSmokeCheck(both, "compound mutation recovery errors");

        // 21. OFF refuses changes made by another process.
        state.Current = 3; state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("external policy edit"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Current == 3, "foreign change preservation");

        // 22. Cancellation after an applied write state.Restores with fresh token.
        state.Current = 1; state.Recorded = false; state.Original = null;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, state.Capture, _ =>
            {
                state.Current = 0;
                afterWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        SpeechModelSmokeCheck(cancelled && state.Current == 1, "post-write cancellation rollback");

        // 23-24. Already-cancelled ON/OFF have no side effects.
        using var precancel = new CancellationTokenSource();
        precancel.Cancel();
        int oldSaves = state.Saves, oldRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore, precancel.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore, precancel.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        SpeechModelSmokeCheck(preOn && preOff && state.Saves == oldSaves && state.Applies == state.OldApplies &&
            state.Restores == oldRestores, "pre-cancelled ON OFF");

        // 25. Cancel after durable state.Capture but before policy mutation.
        using var afterCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true, _ =>
            {
                afterCapture.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        SpeechModelSmokeCheck(cancelled && state.Applies == state.OldApplies, "capture cancellation");
    }
}

