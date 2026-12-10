using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void SettingSyncSmokeAssert(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("SETTING_SYNC_SMOKE_FAILED: " + scenario);
    }

    private static void CheckSettingSyncDefinitionCases()
    {
        // 1. Catalog integration and six distinct groups retain the existing ID.
        var definition = SettingSyncOff();
        SettingSyncSmokeAssert(definition.Id == SettingSyncTweakId &&
               definition.Section == "privacy" &&
               !definition.Recommended &&
               !definition.RequiresAdmin &&
               definition.RevertAsync is not null &&
               definition.RevertMode == "Explicit" &&
               SettingSyncGroups.Length == 6 &&
               SettingSyncGroups.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 6,
               "catalog wiring");
    }

    private sealed class SettingSyncSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int WritesBeforeBackupFailure { get; set; }
        internal int[] All { get; set; } = new[] { 0, 1, 2, 3, 4, 5 };
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static SettingSyncSmokeState CreateSettingSyncSmokeState()
    {
        var state = new SettingSyncSmokeState();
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
        state.Restore = (index, token) =>
        {
            SettingSyncSmokeAssert(!token.IsCancellationRequested, "rollback was cancelled");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunSettingSyncMutationCasesAsync(SettingSyncSmokeState state)
    {
        // 2. Successful enable: one batch state.Capture, one batch mutation.
        await ExecuteSettingSyncMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        SettingSyncSmokeAssert(state.Captures == 1 && state.Writes == 1 && state.Restored.Count == 0, "enable");

        // 3. OFF: state.Restore state.All originals and never recapture or write defaults.
        await ExecuteSettingSyncMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        SettingSyncSmokeAssert(state.Captures == 1 && state.Writes == 1 && state.Restored.SequenceEqual(state.All), "disable");
        state.Restored.Clear();

        // 4. Any partial write must state.Restore state.All six originals.
        bool failedWrite = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture,
                _ => throw new IOException("injected fourth registry write failed"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        SettingSyncSmokeAssert(failedWrite && state.Restored.SequenceEqual(state.All), "partial write rollback");
        state.Restored.Clear();

        // 5. Failed readback must also recover state.All groups.
        bool readbackFailure = false;
        try
        {
            await ExecuteSettingSyncMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected registry readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readbackFailure = true; }
        SettingSyncSmokeAssert(readbackFailure && state.Restored.SequenceEqual(state.All), "readback rollback");
        state.Restored.Clear();
    }

    private static async Task RunSettingSyncFaultCasesAsync(SettingSyncSmokeState state)
    {
        await RunSettingSyncFaultCasesAPhaseAsync(state);
        await RunSettingSyncFaultCasesBPhaseAsync(state);
    }
}

