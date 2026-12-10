using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void StringTweakSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "STRING_TWEAK_SMOKE_FAIL: " + scenario);
    }

    private static void CheckStringTweakDefinitionCases()
    {
        // 1: The real UI catalogue exposes all three unchanged IDs with
        // reversible behavior and without unnecessary UAC on HKCU targets.
        var options = UiTweaks().Take(3).ToArray();
        string[] expected =
        [
            "gt.ui.menudelay",
            "gt.ui.taskbarpreview",
            "gt.ui.cursorblink"
        ];
        StringTweakSmokeCheck(options.Length == 3 &&
              options.Select(x => x.Id).SequenceEqual(expected) &&
              options.All(x => x.RevertAsync != null &&
                               x.RevertMode == "Explicit" &&
                               !x.RequiresAdmin &&
                               !x.Recommended), "catalogue wiring");
    }

    private sealed class StringTweakSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static StringTweakSmokeState CreateStringTweakSmokeState()
    {
        var state = new StringTweakSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            StringTweakSmokeCheck(!token.IsCancellationRequested, "rollback received cancelled token");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunStringTweakMutationCasesAsync(StringTweakSmokeState state)
    {
        // 2: ON state.Captures the original, state.Writes and does not state.Restore.
        await ExecuteStringTweakMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StringTweakSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "enable");

        // 3: OFF state.Restores only, without recapturing or applying defaults.
        await ExecuteStringTweakMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StringTweakSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "disable");

        // 4: Failed state.Write attempts restoration and preserves primary error.
        bool writeError = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry write error"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        StringTweakSmokeCheck(writeError && state.Restores == 2, "write failure rollback");

        // 5: Mismatched registry kind/value is a mutation failure.
        bool verificationError = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { verificationError = true; }
        StringTweakSmokeCheck(verificationError && state.Restores == 3, "readback failure rollback");
    }

    private static async Task RunStringTweakFaultCasesAsync(StringTweakSmokeState state)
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

