using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunServiceStartFaultCasesAsync(ServiceStartSmokeState state)
    {
        // 14. A failed write after changing to Disabled restores Automatic.
        state.Saved = 2; state.Current = 2;
        bool writeFault = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load,
                (desired, _) =>
                {
                    state.ChangeCount++;
                    state.Current = desired;
                    if (desired == 4) throw new IOException("Injected SCM failure after change");
                    return Task.CompletedTask;
                }, state.Safety, CancellationToken.None);
        }
        catch (IOException) { writeFault = true; }
        ServiceStartSmokeCheck(writeFault && state.Current == 2, "partial write rollback");

        // 15. Readback mismatch after successful write also restores the original.
        state.Current = 2; state.Saved = 2;
        int readsAfterMutation = 0;
        bool readbackFault = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name,
                ct =>
                {
                    ct.ThrowIfCancellationRequested();
                    readsAfterMutation++;
                    if (readsAfterMutation == 2)
                        return Task.FromResult<int?>(3); // injected wrong SCM readback
                    return Task.FromResult(state.Current);
                },
                state.Capture, state.Load, state.Change, state.Safety, CancellationToken.None);
        }
        catch (IOException) { readbackFault = true; }
        ServiceStartSmokeCheck(readbackFault && state.Current == 2, "readback fault rollback");

        // 16. Cancellation after setting Disabled restores original (uncancelled).
        state.Current = 2; state.Saved = 2;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load,
                (desired, token) =>
                {
                    // Simulate a completed Windows write followed by cancellation,
                    // not a cancellation that aborts before writing.
                    if (desired == 4)
                    {
                        state.Current = 4;
                        afterWrite.Cancel();
                        return Task.CompletedTask;
                    }
                    if (token.IsCancellationRequested)
                        throw new InvalidOperationException("Cancelled token used for rollback");
                    state.Current = desired;
                    return Task.CompletedTask;
                }, state.Safety, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        ServiceStartSmokeCheck(cancelled && state.Current == 2, "cancelled enable rollback");

        // 17. Rollback failure surfaces together with the original SCM error.
        state.Current = 2; state.Saved = 2;
        bool combined = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load,
                (desired, _) =>
                {
                    if (desired == 4)
                    {
                        state.Current = 4;
                        throw new IOException("Initial SCM error after write");
                    }
                    // Simulate a rejected rollback before changing the type.
                    throw new UnauthorizedAccessException("Rollback SCM error");
                }, state.Safety, CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        ServiceStartSmokeCheck(combined && state.Current == 4, "compound rollback exception");
        state.Current = 2;

        // 18. Already-cancelled ON/OFF must not capture, write or restore.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        state.EarlierChanges = state.ChangeCount;
        state.EarlierCaptures = state.CaptureCount;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ServiceStartSmokeCheck(preOn && preOff && state.ChangeCount == state.EarlierChanges &&
              state.CaptureCount == state.EarlierCaptures, "pre-cancelled requests");

        // 19. Boot/start drivers with Start 0/1 must not be disabled by this UI.
        state.Current = 1; state.Saved = null;
        bool bootBlocked = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, CancellationToken.None);
        }
        catch (InvalidOperationException) { bootBlocked = true; }
        ServiceStartSmokeCheck(bootBlocked && state.ChangeCount == state.EarlierChanges &&
              state.CaptureCount == state.EarlierCaptures, "boot driver blocked");

        // 20. Nonexistent service must fail without changing other SCM entries.
        state.Current = null; state.Saved = null;
        bool missingService = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, CancellationToken.None);
        }
        catch (InvalidOperationException) { missingService = true; }
        ServiceStartSmokeCheck(missingService && state.ChangeCount == state.EarlierChanges,
            "missing Windows service");
    }
}

