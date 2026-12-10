using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunStringTweakFaultCases69Async(StringTweakSmokeState state)
    {
        // 6: Failure to persist original must prevent any state.Write.
        state.OldWrites = state.Writes;
        bool backupError = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true,
                _ => throw new IOException("injected backup persistence failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupError = true; }
        StringTweakSmokeCheck(backupError && state.Writes == state.OldWrites && state.Restores == 3, "fail-closed backup");

        // 7: No saved original on OFF must be an error, never silent deletion.
        bool missingOriginal = false;
        try
        {
            await ExecuteStringTweakMutationAsync(false, state.Capture, state.Write,
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (InvalidOperationException) { missingOriginal = true; }
        StringTweakSmokeCheck(missingOriginal && state.Writes == state.OldWrites, "missing original");

        // 8: Both an original state.Write exception and a state.Restore exception survive.
        bool combined = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected verification error"),
                _ => Task.FromException<bool>(new UnauthorizedAccessException("injected restore error")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is InvalidDataException &&
                       ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        StringTweakSmokeCheck(combined, "compound exceptions");

        // 9: Missing rollback after mutation also returns both error causes.
        bool failedRecovery = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new IOException("injected partial mutation"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            failedRecovery = ex.InnerExceptions.Count == 2 &&
                             ex.InnerExceptions[0] is IOException &&
                             ex.InnerExceptions[1] is InvalidOperationException;
        }
        StringTweakSmokeCheck(failedRecovery, "missing rollback after mutation");
    }

    private static async Task RunStringTweakFaultCases1013Async(StringTweakSmokeState state)
    {
        // 10: Cancellation after a simulated state.Write must run uncancelled state.Restore.
        using var midWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ =>
                {
                    midWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, midWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        StringTweakSmokeCheck(cancelled && state.Restores == 4, "cancelled write rollback");

        // 11: A request cancelled before ON does nothing.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int oldCaptures = state.Captures, oldRestores = state.Restores;
        bool cancelledBeforeStart = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { cancelledBeforeStart = true; }
        StringTweakSmokeCheck(cancelledBeforeStart && state.Captures == oldCaptures &&
              state.Writes == state.OldWrites && state.Restores == oldRestores, "pre-cancel ON");

        // 12: A pre-cancelled OFF must also leave originals untouched.
        bool cancelledDisable = false;
        try
        {
            await ExecuteStringTweakMutationAsync(false, state.Capture, state.Write, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { cancelledDisable = true; }
        StringTweakSmokeCheck(cancelledDisable && state.Restores == oldRestores, "pre-cancel OFF");

        // 13: Cancellation during state.Capture prevents the first registry state.Write.
        using var afterCapture = new CancellationTokenSource();
        bool captureCancelled = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true,
                _ =>
                {
                    afterCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Write, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { captureCancelled = true; }
        StringTweakSmokeCheck(captureCancelled && state.Writes == state.OldWrites && state.Restores == oldRestores,
              "cancellation during capture");
    }
}

