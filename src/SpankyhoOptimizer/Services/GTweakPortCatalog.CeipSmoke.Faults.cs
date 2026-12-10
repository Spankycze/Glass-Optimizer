using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunCeipFaultCasesAsync(CeipSmokeState state)
    {
        // 16. A missing original must never force DWORD 1 or delete a key.
        state.OldWrites = state.Writes;
        state.Failed = false;
        try
        {
            await ExecuteCeipMutationAsync(false, state.Save, state.Apply,
                _ => throw new InvalidOperationException("missing first-activation receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        CeipSmokeCheck(state.Failed && state.Writes == state.OldWrites, "missing original fails closed");

        // 17. Failed durable backup prevents the first registry mutation.
        state.Failed = false;
        try
        {
            await ExecuteCeipMutationAsync(true,
                _ => throw new IOException("simulated backup disk fault"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        CeipSmokeCheck(state.Failed && state.Writes == state.OldWrites, "backup failure prevents write");

        // 18. A partial registry write invokes uncancelled restoration.
        state.Current = 1; state.Original = null; state.Saved = false;
        state.Failed = false;
        try
        {
            await ExecuteCeipMutationAsync(true, state.Save, _ =>
            {
                state.Current = 0;
                throw new IOException("simulated partial write");
            }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        CeipSmokeCheck(state.Failed && state.Current == 1, "partial write rollback");

        // 19. Incorrect DWORD kind or readback also triggers rollback.
        state.Current = 1; state.Original = null; state.Saved = false;
        state.Failed = false;
        try
        {
            await ExecuteCeipMutationAsync(true, state.Save, _ =>
            {
                state.Current = 0;
                throw new InvalidDataException("simulated wrong readback");
            }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        CeipSmokeCheck(state.Failed && state.Current == 1, "readback rollback");

        // 20. Mutation AND rollback errors must both be observable.
        bool both = false;
        try
        {
            await ExecuteCeipMutationAsync(true, state.Save,
                _ => throw new IOException("primary failure"),
                _ => throw new UnauthorizedAccessException("rollback failure"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            both = ex.InnerExceptions.Count == 2 &&
                   ex.InnerExceptions[0] is IOException &&
                   ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        CeipSmokeCheck(both, "combined failures");

        // 21. OFF protects a setting changed by another program.
        state.Current = 1;
        state.Failed = false;
        try
        {
            await ExecuteCeipMutationAsync(false, state.Save, state.Apply,
                _ => throw new InvalidOperationException("external edit"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        CeipSmokeCheck(state.Failed && state.Current == 1, "do not overwrite third-party edit");

        // 22. Cancellation AFTER a write still runs uncancelled rollback.
        state.Current = 1; state.Original = null; state.Saved = false;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteCeipMutationAsync(true, state.Save, _ =>
            {
                state.Current = 0;
                afterWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        CeipSmokeCheck(cancelled && state.Current == 1, "post-write cancellation rollback");

        // 23-24. Pre-cancelled ON/OFF do not touch any state.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int beforeSaves = state.Saves, beforeWrites = state.Writes, beforeRestores = state.Restores;
        bool preOn = false, preOff = false;
        try { await ExecuteCeipMutationAsync(true, state.Save, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOn = true; }
        try { await ExecuteCeipMutationAsync(false, state.Save, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOff = true; }
        CeipSmokeCheck(preOn && preOff && state.Saves == beforeSaves && state.Writes == beforeWrites &&
              state.Restores == beforeRestores, "pre-cancelled ON/OFF");

        // 25. Cancellation after backup but before write changes nothing.
        using var afterCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteCeipMutationAsync(true, _ =>
            {
                afterCapture.Cancel();
                return Task.CompletedTask;
            }, state.Apply, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        CeipSmokeCheck(cancelled && state.Writes == beforeWrites, "cancelled after capture");
    }
}

