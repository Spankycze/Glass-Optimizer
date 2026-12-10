using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunWallpaperFaultCasesAsync(WallpaperSmokeState state)
    {
        // 11. OFF with no backup never invents an original value.
        state.Failed = false;
        state.OldWrites = state.Writes;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("no durable backup"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        WallpaperSmokeCheck(state.Failed && state.Writes == state.OldWrites, "missing backup fails closed");

        // 12. If state.Capture cannot persist backup, the registry is untouched.
        state.Failed = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true,
                _ => throw new IOException("simulated disk write failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        WallpaperSmokeCheck(state.Failed && state.Writes == state.OldWrites, "capture failure no write");

        // 13. A state.Failed write after a partial mutation triggers state.Original state.Restore.
        state.Current = 75; state.BackedUp = false; state.Original = null;
        state.Failed = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 100;
                    throw new IOException("simulated HKCU write fault");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        WallpaperSmokeCheck(state.Failed && state.Current == 75, "partial write rollback");

        // 14. A wrong kind/readback also state.Restores the state.Original.
        state.Current = 75; state.BackedUp = false; state.Original = null;
        state.Failed = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 100;
                    throw new InvalidDataException("simulated value kind mismatch");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        WallpaperSmokeCheck(state.Failed && state.Current == 75, "readback rollback");

        // 15. If both mutation and rollback fail, report both reasons.
        bool combined = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, state.Capture,
                _ => throw new IOException("write failed"),
                _ => throw new UnauthorizedAccessException("rollback denied"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        WallpaperSmokeCheck(combined, "compound errors preserved");

        // 16. A user change to a non-100 value on OFF is protected by the
        // production state.Restore delegate rather than overwritten.
        state.Current = 85;
        state.Failed = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("external wallpaper edit"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        WallpaperSmokeCheck(state.Failed && state.Current == 85, "external edit preserved");

        // 17. Post-write cancellation state.Restores with an uncancelled token.
        state.Current = 75; state.BackedUp = false; state.Original = null;
        using var midWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 100;
                    midWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, midWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        WallpaperSmokeCheck(cancelled && state.Current == 75, "cancelled write rollback");

        // 18. Pre-cancelled ON and OFF and state.Capture-time cancellation are no-ops.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int oldCaptures = state.Captures, oldRestores = state.Restores, previousWrites = state.Writes;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        using var duringCapture = new CancellationTokenSource();
        bool captureCancelled = false;
        try
        {
            await ExecuteWallpaperQualityMutationAsync(true, _ =>
            {
                duringCapture.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, duringCapture.Token);
        }
        catch (OperationCanceledException) { captureCancelled = true; }
        WallpaperSmokeCheck(preOn && preOff && captureCancelled &&
              oldCaptures == state.Captures && oldRestores == state.Restores &&
              previousWrites == state.Writes, "pre-cancel/capture cancel");
    }
}

