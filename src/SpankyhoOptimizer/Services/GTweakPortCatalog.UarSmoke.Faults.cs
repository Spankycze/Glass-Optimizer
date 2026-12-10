using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunUarFaultCasesAsync(UarSmokeState state)
    {
        // 17. Missing receipt on OFF fails closed without touching registry.
        state.Failed = false;
        state.BeforeWrites = state.Writes;
        try
        {
            await ExecuteUarMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidDataException("no original"),
                CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        UarSmokeAssert(state.Failed && state.Writes == state.BeforeWrites, "missing receipt");

        // 18. An atomic receipt storage error prevents any registry write.
        state.Failed = false;
        try
        {
            await ExecuteUarMutationAsync(true,
                _ => throw new IOException("storage error"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        UarSmokeAssert(state.Failed && state.Writes == state.BeforeWrites, "capture fault");

        // 19. A partially written policy triggers rollback to the original.
        state.Value = 0; state.First = null; state.Saved = false; state.Failed = false;
        try
        {
            await ExecuteUarMutationAsync(true, state.Capture, _ =>
            {
                state.Value = 1;
                throw new IOException("partial registry write");
            }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        UarSmokeAssert(state.Failed && state.Value == 0, "partial write rollback");

        // 20. A readback verification failure also triggers rollback.
        state.Value = 0; state.First = null; state.Saved = false; state.Failed = false;
        try
        {
            await ExecuteUarMutationAsync(true, state.Capture, _ =>
            {
                state.Value = 1;
                throw new InvalidDataException("incorrect DWORD kind");
            }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        UarSmokeAssert(state.Failed && state.Value == 0, "readback fault rollback");

        // 21. Preserve both mutation and rollback errors.
        bool compound = false;
        try
        {
            await ExecuteUarMutationAsync(true, state.Capture,
                _ => throw new IOException("write failed"),
                _ => throw new UnauthorizedAccessException("restore failed"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        UarSmokeAssert(compound, "combined failures");

        // 22. Never overwrite an external OFF-time edit.
        state.Value = 5; state.Failed = false;
        try
        {
            await ExecuteUarMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("foreign edit"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        UarSmokeAssert(state.Failed && state.Value == 5, "external modification protection");

        // 23. After-write cancellation still calls uncancelled state.Restore.
        state.Value = 0; state.First = null; state.Saved = false;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteUarMutationAsync(true, state.Capture, _ =>
            {
                state.Value = 1;
                afterWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        UarSmokeAssert(cancelled && state.Value == 0, "post-write cancel restore");

        // 24. Already cancelled ON and OFF do not state.Capture or write.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int oldCaptures = state.Captures, oldRestores = state.Restores;
        bool preOn = false, preOff = false;
        try { await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOn = true; }
        try { await ExecuteUarMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOff = true; }
        UarSmokeAssert(preOn && preOff && state.Captures == oldCaptures &&
            state.Restores == oldRestores && state.Writes == state.BeforeWrites, "pre-cancelled actions");

        // 25. Cancellation during receipt write prevents policy modification.
        using var afterCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteUarMutationAsync(true, _ =>
            {
                afterCapture.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        UarSmokeAssert(cancelled && state.Writes == state.BeforeWrites, "capture cancellation");
    }
}

