using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunLockFaultCasesPartAAsync(LockScreenTimeoutSmokeState state)
    {
        // 8: OFF without a saved original refuses guessed changes.
        state.OldWrites = state.Writes;
        state.Threw = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply,
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Threw = true; }
        LockScreenTimeoutSmokeCheck(state.Threw && state.Writes == state.OldWrites, "no backup fails closed");

        // 9: Capture failure must stop the first HKLM write.
        state.Threw = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true,
                _ => throw new IOException("simulated backup disk error"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Threw = true; }
        LockScreenTimeoutSmokeCheck(state.Threw && state.Writes == state.OldWrites, "capture failure");

        // 10: Partial write fault state.Restores state.Original.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        state.Threw = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    throw new IOException("simulated HKLM write fault");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Threw = true; }
        LockScreenTimeoutSmokeCheck(state.Threw && state.Current == 1, "partial write rollback");

        // 11: Wrong DWORD readback state.Restores state.Original.
        await RunLockFaultCasesPartAAsyncPhase(state);
    }

    private static async Task RunLockFaultCasesPartBAsync(LockScreenTimeoutSmokeState state)
    {
        state.Current = 1;
        state.Threw = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("another app changed Attributes"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Threw = true; }
        LockScreenTimeoutSmokeCheck(state.Threw && state.Current == 1, "external power policy edit preserved");

        // 15: Cancellation AFTER mutation attempts uncancelled state.Restore.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    afterWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        LockScreenTimeoutSmokeCheck(cancelled && state.Current == 1, "post-write cancellation rollback");

        // 16-17: Pre-cancelled ON and OFF are no-ops.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int previousWrites = state.Writes, previousCaptures = state.Captures, previousRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        LockScreenTimeoutSmokeCheck(preOn && preOff && state.Writes == previousWrites &&
              state.Captures == previousCaptures && state.Restores == previousRestores,
              "pre-cancelled commands");

        // 18: Cancellation during state.Capture prevents the first write.
        using var cancelledCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true,
                _ =>
                {
                    cancelledCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Apply, state.Restore, cancelledCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        LockScreenTimeoutSmokeCheck(cancelled && state.Writes == previousWrites, "capture cancellation");
    }

}
