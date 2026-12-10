using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void RotatingLockScreenSmokeEnsure(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(
            "ROTATING_LOCK_SCREEN_SMOKE: " + scenario);
    }

    private static void CheckRotatingLockScreenDefinitionCases()
    {
        var def = RotatingLockScreenOff();
        RotatingLockScreenSmokeEnsure(def.Id == RotatingLockScreenId && def.Section == "privacy" &&
            def.SetAsync != null && def.RevertAsync != null && !def.Recommended,
            "catalog metadata and explicit restore");
        RotatingLockScreenSmokeEnsure(RotatingLockScreenNames.Distinct(StringComparer.Ordinal).Count() == 3,
            "distinct registry targets");
    }

    private sealed class RotatingLockScreenSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal List<int> Recovered { get; set; } = new();
        internal int PreviousWrites { get; set; }
        internal int PreviousRestores { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static RotatingLockScreenSmokeState CreateRotatingLockScreenSmokeState()
    {
        var state = new RotatingLockScreenSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = (i, token) =>
        {
            RotatingLockScreenSmokeEnsure(!token.IsCancellationRequested, "recovery token cancelled");
            state.Recovered.Add(i);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunRotatingLockScreenMutationCasesAsync(RotatingLockScreenSmokeState state)
    {
        // 1. Enabling state.Captures once and state.Writes once.
        await ExecuteRotatingLockScreenMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        RotatingLockScreenSmokeEnsure(state.Captures == 1 && state.Writes == 1 && state.Recovered.Count == 0, "enable");

        // 2. Disabling restores all three, without capturing/writing again.
        await ExecuteRotatingLockScreenMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        RotatingLockScreenSmokeEnsure(state.Captures == 1 && state.Writes == 1 && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }),
            "disable returns original values");
        state.Recovered.Clear();

        // 3. An error after partially changing Windows restores all targets.
        bool writeFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture,
                _ => throw new IOException("injected second registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeFault = true; }
        RotatingLockScreenSmokeEnsure(writeFault && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }), "partial write fault");
        state.Recovered.Clear();

        // 4. A wrong readback must also state.Restore all three originals.
        bool mismatch = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected registry readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { mismatch = true; }
        RotatingLockScreenSmokeEnsure(mismatch && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }), "readback mismatch");
        state.Recovered.Clear();
    }

    private static async Task RunRotatingLockScreenFaultCasesAsync(RotatingLockScreenSmokeState state)
    {
        // 5. Failed backup must prevent any Windows mutation or rollback.
        state.PreviousWrites = state.Writes; state.PreviousRestores = state.Recovered.Count;
        bool backupFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true,
                _ => throw new IOException("injected backup persistence failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        RotatingLockScreenSmokeEnsure(backupFault && state.Writes == state.PreviousWrites && state.Recovered.Count == state.PreviousRestores,
            "backup persistence fail closed");

        // 6. A failed state.Restore must not prevent restoring the remaining keys.
        bool restoreFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Recovered.Add(i);
                if (i == 0) throw new IOException("injected first restoration error");
                return Task.FromResult(i != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { restoreFault = ex.InnerExceptions.Count == 2; }
        RotatingLockScreenSmokeEnsure(restoreFault && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }),
            "independent restore failure");
        state.Recovered.Clear();

        // 7. A cancelled operation after a mutation still runs full rollback.
        using var afterMutation = new CancellationTokenSource();
        bool cancellation = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture, _ =>
            {
                afterMutation.Cancel();
                return Task.CompletedTask;
            }, state.Restore, afterMutation.Token);
        }
        catch (OperationCanceledException) { cancellation = true; }
        RotatingLockScreenSmokeEnsure(cancellation && state.Recovered.SequenceEqual(new[] { 0, 1, 2 }), "cancellation rollback");
        state.Recovered.Clear();

        // 8. Keep both original mutation failure and recovery failure.
        bool combinedFault = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture,
                _ => throw new IOException("injected write error"),
                (i, _) => Task.FromResult(i != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combinedFault = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RotatingLockScreenSmokeEnsure(combinedFault, "combined mutation and recovery failure");

        // 9. A pre-cancelled enable does not save or change anything.
        using var beforeStart = new CancellationTokenSource();
        beforeStart.Cancel();
        int originalCaptures = state.Captures, originalWrites = state.Writes;
        bool preCancelled = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(true, state.Capture, state.Apply, state.Restore,
                beforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        RotatingLockScreenSmokeEnsure(preCancelled && state.Captures == originalCaptures &&
            state.Writes == originalWrites && state.Recovered.Count == 0, "pre-cancelled enable");

        // 10. Pre-cancelled disable must not touch stored originals.
        preCancelled = false;
        try
        {
            await ExecuteRotatingLockScreenMutationAsync(false, state.Capture, state.Apply, state.Restore,
                beforeStart.Token);
        }
        catch (OperationCanceledException) { preCancelled = true; }
        RotatingLockScreenSmokeEnsure(preCancelled && state.Recovered.Count == 0, "pre-cancelled disable");
    }
}

