using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void RealtekIdleSmokeRequire(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException("REALTEK_IDLE_SMOKE_FAIL: " + scenario);
    }

    private static void CheckRealtekIdleDefinitionCases()
    {
        var definition = RealtekAudioIdlePowerOff();
        RealtekIdleSmokeRequire(definition.Id == RealtekIdleId && definition.Section == "system" &&
            definition.RevertAsync is not null && definition.RequiresAdmin &&
            !definition.Recommended && RealtekIdleNames.Distinct().Count() == 3,
            "catalog wiring");
    }

    private sealed class RealtekIdleSmokeState
    {
        internal int Backups { get; set; }
        internal int Applies { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int[] All { get; set; } = new[] { 0, 1, 2 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static RealtekIdleSmokeState CreateRealtekIdleSmokeState()
    {
        var state = new RealtekIdleSmokeState();
        state.Capture = _ =>
        {
            state.Backups++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Applies++;
            return Task.CompletedTask;
        };
        state.Restore = (index, ct) =>
        {
            RealtekIdleSmokeRequire(!ct.IsCancellationRequested, "rollback uses cancelled token");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunRealtekIdleMutationCasesAsync(RealtekIdleSmokeState state)
    {
        // 1. Enable is exactly one group backup and one grouped write.
        await ExecuteRealtekIdleMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        RealtekIdleSmokeRequire(state.Backups == 1 && state.Applies == 1 && state.Restored.Count == 0, "enable");

        // 2. OFF must work with saved backup paths and no rediscovery/writes.
        await ExecuteRealtekIdleMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        RealtekIdleSmokeRequire(state.Backups == 1 && state.Applies == 1 && state.Restored.SequenceEqual(state.All), "OFF originals");
        state.Restored.Clear();

        // 3. A broken second write restores state.All three originals.
        bool partialWrite = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new IOException("second write fault"), state.Restore, CancellationToken.None);
        }
        catch (IOException) { partialWrite = true; }
        RealtekIdleSmokeRequire(partialWrite && state.Restored.SequenceEqual(state.All), "partial write rollback");
        state.Restored.Clear();

        // 4. A failed binary readback restores originals.
        bool readback = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("binary readback mismatch"), state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readback = true; }
        RealtekIdleSmokeRequire(readback && state.Restored.SequenceEqual(state.All), "readback rollback");
        state.Restored.Clear();
    }

    private static async Task RunRealtekIdleFaultCasesAsync(RealtekIdleSmokeState state)
    {
        int priorApplies = await RunRealtekIdleFaultCases58Async(state);
        await RunRealtekIdleFaultCases911Async(state, priorApplies);
    }
}

