using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void DesktopLabelShadowSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("DESKTOP_SHADOW_TEST_FAILED: " + scenario);
    }

    private sealed class DesktopLabelShadowSmokeState
    {
        internal int Captured { get; set; }
        internal int Writes { get; set; }
        internal int Restored { get; set; }
        internal bool? LastValue { get; set; }
        internal int PriorWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<bool, CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static DesktopLabelShadowSmokeState CreateDesktopLabelShadowSmokeState()
    {
        var state = new DesktopLabelShadowSmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            return Task.CompletedTask;
        };
        state.Write = (s, _) =>
        {
            state.Writes++;
            state.LastValue = s;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            DesktopLabelShadowSmokeCheck(!ct.IsCancellationRequested, "cancelled rollback token");
            state.Restored++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunDesktopLabelShadowMutationCasesAsync(DesktopLabelShadowSmokeState state)
    {
        // 1. Turn on explicitly.
        await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        DesktopLabelShadowSmokeCheck(state.Captured == 1 && state.Writes == 1 && state.LastValue == true && state.Restored == 0, "enable");

        // 2. Turn off explicitly, rather than restoring an originally-enabled setting.
        await ExecuteDesktopLabelShadowMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        DesktopLabelShadowSmokeCheck(state.Captured == 2 && state.Writes == 2 && state.LastValue == false && state.Restored == 0, "disable");
    }

    private static async Task RunDesktopLabelShadowFaultCasesAsync(DesktopLabelShadowSmokeState state)
    {
        // 3. Partial enable state.Write restores the saved original.
        bool onFailed = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture,
                (_, _) => throw new IOException("injected on-write fault"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { onFailed = true; }
        DesktopLabelShadowSmokeCheck(onFailed && state.Restored == 1, "enable write rollback");

        // 4. Partial disable state.Write restores the saved original.
        bool offFailed = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(false, state.Capture,
                (_, _) => throw new IOException("injected off-write fault"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { offFailed = true; }
        DesktopLabelShadowSmokeCheck(offFailed && state.Restored == 2, "disable write rollback");

        // 5. Failed post-state.Write readback restores the original.
        bool mismatch = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture,
                (_, _) => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { mismatch = true; }
        DesktopLabelShadowSmokeCheck(mismatch && state.Restored == 3, "failed readback");

        // 6. Cancellation during a state.Write still executes uncancelled rollback.
        using var cts = new CancellationTokenSource();
        bool wasCancelled = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture,
                (_, _) =>
                {
                    cts.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, cts.Token);
        }
        catch (OperationCanceledException) { wasCancelled = true; }
        DesktopLabelShadowSmokeCheck(wasCancelled && state.Restored == 4, "cancellation rollback");

        // 7. Failed backup cannot proceed to any registry state.Write.
        state.PriorWrites = state.Writes;
        bool backupFailed = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true,
                _ => throw new IOException("injected backup failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFailed = true; }
        DesktopLabelShadowSmokeCheck(backupFailed && state.Writes == state.PriorWrites && state.Restored == 4, "backup fail closed");

        // 8. Missing original backup must not be reported as state.Restored.
        bool missingBackup = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture,
                (_, _) => throw new IOException("injected write fault"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingBackup = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is InvalidOperationException;
        }
        DesktopLabelShadowSmokeCheck(missingBackup, "missing rollback backup");

        // 9. Preserve both the original error and a thrown rollback exception.
        bool compoundFailure = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(false, state.Capture,
                (_, _) => throw new InvalidDataException("injected verification failure"),
                _ => Task.FromException<bool>(new IOException("injected restore failure")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compoundFailure = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is IOException;
        }
        DesktopLabelShadowSmokeCheck(compoundFailure, "combined errors");

        // 10. Request cancelled before start never captures/state.Writes/restores.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int priorCaptures = state.Captured, priorRestores = state.Restored;
        bool preCancelThrown = false;
        try
        {
            await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture, state.Write,
                state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelThrown = true; }
        DesktopLabelShadowSmokeCheck(preCancelThrown && state.Captured == priorCaptures && state.Restored == priorRestores
              && state.Writes == state.PriorWrites, "pre-cancel leaves state intact");
    }
}

