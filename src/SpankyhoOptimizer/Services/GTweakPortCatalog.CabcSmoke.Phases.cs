using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CabcSmokeEnsure(bool test, string scenario)
    {
        if (!test) throw new InvalidOperationException("CABC_MUTATION_SMOKE_FAIL: " + scenario);
    }

    private static void CheckCabcDefinitionCases()
    {
        // 1. Production catalogue remains optional, explicit and reversible.
        var tweak = AdaptiveBrightnessOff();
        CabcSmokeEnsure(tweak.Id == CabcTweakId && tweak.Section == "ui" &&
            !tweak.Recommended && tweak.RequiresAdmin &&
            tweak.RevertAsync != null && tweak.RevertMode == "Explicit" &&
            CabcBackupIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2,
            "catalogue wiring");
    }

    private sealed class CabcSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restores { get; set; } = new();
        internal int PreviousWrites { get; set; }
        internal int[] Both { get; set; } = new[] { 0, 1 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static CabcSmokeState CreateCabcSmokeState()
    {
        var state = new CabcSmokeState();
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
        state.Restore = (i, ct) =>
        {
            CabcSmokeEnsure(!ct.IsCancellationRequested, "cancelled restore");
            state.Restores.Add(i);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunCabcMutationCasesAsync(CabcSmokeState state)
    {
        // 2. ON: persisted originals must precede one batch mutation.
        await ExecuteCabcMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        CabcSmokeEnsure(state.Captures == 1 && state.Writes == 1 && state.Restores.Count == 0, "enable");

        // 3. OFF state.Restores state.Both originals; it does not recapture or write defaults.
        await ExecuteCabcMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        CabcSmokeEnsure(state.Captures == 1 && state.Writes == 1 && state.Restores.SequenceEqual(state.Both),
            "disable restores originals");
        state.Restores.Clear();

        // 4. A partial write error state.Restores state.Both values.
        bool writeError = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture,
                _ => throw new IOException("injected second write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        CabcSmokeEnsure(writeError && state.Restores.SequenceEqual(state.Both), "partial write rollback");
        state.Restores.Clear();

        // 5. Failed registry value/kind readback triggers recovery.
        bool verifyError = false;
        try
        {
            await ExecuteCabcMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { verifyError = true; }
        CabcSmokeEnsure(verifyError && state.Restores.SequenceEqual(state.Both), "readback rollback");
        state.Restores.Clear();
    }

    private static async Task RunCabcFaultCasesAsync(CabcSmokeState state)
    {
        await RunCabcFaultCases69Async(state);
        await RunCabcFaultCases1012Async(state);
    }
}

