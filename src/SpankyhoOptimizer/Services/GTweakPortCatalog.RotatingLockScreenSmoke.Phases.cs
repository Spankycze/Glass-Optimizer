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
        await RunRotatingLockScreenFaultCasesAPhaseAsync(state);
        await RunRotatingLockScreenFaultCasesBPhaseAsync(state);
    }
}

