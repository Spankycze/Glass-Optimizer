using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void StartLayoutSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "START_LAYOUT_SMOKE_FAIL: " + scenario);
    }

    private static void CheckStartLayoutDefinitionCases()
    {
        // 1: An incomplete Start policy is not a successfully applied tweak.
        StartLayoutSmokeCheck(!AreStartLayoutTargetsApplied(false, false) &&
              !AreStartLayoutTargetsApplied(false, true) &&
              !AreStartLayoutTargetsApplied(true, false) &&
              AreStartLayoutTargetsApplied(true, true), "both targets required");

        // 2: Production catalogue keeps its original ID and settings contract.
        var tweak = StartMenuLayoutTweak();
        StartLayoutSmokeCheck(tweak.Id == "gt.ui.startlayout" && tweak.Section == "ui" &&
              !tweak.Recommended && tweak.RequiresAdmin && tweak.RestartRequired &&
              tweak.RevertAsync is not null && tweak.RevertMode == "Explicit",
              "catalogue binding");

    }

    private sealed class StartLayoutSmokeState
    {
        internal int Saved { get; set; }
        internal int Writes { get; set; }
        internal int OldWrites { get; set; }
        internal List<int> Restores { get; set; } = new();
        internal int[] Both { get; set; } = new[] { 0, 1 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static StartLayoutSmokeState CreateStartLayoutSmokeState()
    {
        var state = new StartLayoutSmokeState();
        state.Capture = _ =>
        {
            state.Saved++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = (index, token) =>
        {
            StartLayoutSmokeCheck(!token.IsCancellationRequested, "recovery cancelled");
            state.Restores.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunStartLayoutMutationCasesAsync(StartLayoutSmokeState state)
    {
        // 3: ON stores original states before writing.
        await ExecuteStartLayoutMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StartLayoutSmokeCheck(state.Saved == 1 && state.Writes == 1 && state.Restores.Count == 0, "enable");

        // 4: OFF only state.Restores state.Both originals.
        await ExecuteStartLayoutMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StartLayoutSmokeCheck(state.Saved == 1 && state.Writes == 1 && state.Restores.SequenceEqual(state.Both), "disable");
        state.Restores.Clear();

        // 5: A fault in the second state.Write state.Restores state.Both hives.
        bool writeFault = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture,
                _ => throw new IOException("injected HKLM write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeFault = true; }
        StartLayoutSmokeCheck(writeFault && state.Restores.SequenceEqual(state.Both), "partial write rollback");
        state.Restores.Clear();

        // 6: Incorrect type or value readback also rolls back state.Both.
        bool readback = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected policy readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readback = true; }
        StartLayoutSmokeCheck(readback && state.Restores.SequenceEqual(state.Both), "readback rollback");
        state.Restores.Clear();

        // 7: Backup failure prevents any registry changes.
        state.OldWrites = state.Writes;
        bool backupFault = false;
        try
        {
            await ExecuteStartLayoutMutationAsync(true,
                _ => throw new IOException("injected backup failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        StartLayoutSmokeCheck(backupFault && state.Writes == state.OldWrites && state.Restores.Count == 0, "fail closed backup");
    }
}

