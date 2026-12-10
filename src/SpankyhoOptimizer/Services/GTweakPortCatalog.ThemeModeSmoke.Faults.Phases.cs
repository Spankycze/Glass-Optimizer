using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunThemeFaultCasesPartAAsync(ThemeModeSmokeState state)
    {
        // 9. Missing backup on OFF fails closed; no forced light DWORD.
        int beforeWrites = state.Writes;
        bool missingBackup = false;
        try
        {
            await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write,
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (InvalidOperationException) { missingBackup = true; }
        ThemeModeSmokeCheck(missingBackup && state.Writes == beforeWrites, "OFF with missing backup");

        // 10. Failed backup storage prevents all registry mutations.
        state.FailedCapture = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true,
                _ => throw new IOException("injected backup storage failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.FailedCapture = true; }
        ThemeModeSmokeCheck(state.FailedCapture && state.Writes == beforeWrites, "backup fail closed");

        // 11. Failed state.Write state.Restores first recorded state.Original.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        bool writeFailed = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 0;
                    throw new IOException("simulated partial registry write");
                }, state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeFailed = true; }
        ThemeModeSmokeCheck(writeFailed && state.Current == 1, "failed write rollback");

        // 12. Incorrect kind/readback also state.Restores the state.Original.
        await RunThemeFaultCasesPartAAsyncPhase(state);
    }

    private static async Task RunThemeFaultCasesPartBAsync(ThemeModeSmokeState state)
    {
        // production state.Restore delegate instead of replacing the user setting.
        state.Current = 1;
        bool thirdParty = false;
        try
        {
            await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write,
                _ => throw new InvalidOperationException("user changed theme externally"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { thirdParty = true; }
        ThemeModeSmokeCheck(thirdParty && state.Current == 1, "external theme preserved");

        // 16. Cancellation after a state.Write triggers uncancelled restoration.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        using var afterWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 0;
                    afterWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        ThemeModeSmokeCheck(cancelled && state.Current == 1, "post-write cancellation rollback");

        // 17-18. Already-cancelled ON/OFF perform no work.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int priorWrites = state.Writes, priorCaptures = state.Captured, priorRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ThemeModeSmokeCheck(preOn && preOff && state.Writes == priorWrites &&
              state.Captured == priorCaptures && state.Restores == priorRestores,
              "pre-cancelled actions");

        // 19. Cancellation during state.Capture prevents even the first state.Write.
        using var afterCapture = new CancellationTokenSource();
        cancelled = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, _ =>
                {
                    afterCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Write, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        ThemeModeSmokeCheck(cancelled && state.Writes == priorWrites, "cancel during backup");
    }

}
