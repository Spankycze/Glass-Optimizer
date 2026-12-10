using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void FilterKeysSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("FILTER_KEYS_SHORTCUT_SMOKE: " + scenario);
    }

    private static void CheckFilterKeysDefinitionCases()
    {
        var tweak = StickyFilterShortcutsOff();
        FilterKeysSmokeCheck(tweak.Id == FilterKeysShortcutId &&
              tweak.Section == "ui" && !tweak.Recommended &&
              !tweak.RequiresAdmin && tweak.RevertAsync is not null &&
              tweak.RevertMode == "Explicit", "catalogue wiring");
    }

    private sealed class FilterKeysSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int WritesBeforeFailure { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static FilterKeysSmokeState CreateFilterKeysSmokeState()
    {
        var state = new FilterKeysSmokeState();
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
        state.Restore = token =>
        {
            FilterKeysSmokeCheck(!token.IsCancellationRequested, "rollback cancelled");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunFilterKeysMutationCasesAsync(FilterKeysSmokeState state)
    {
        // Enable state.Captures once and state.Writes once, without an unnecessary state.Restore.
        await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        FilterKeysSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "successful enable");

        // Disable state.Restores the saved original, not a synthetic default or deletion.
        await ExecuteFilterKeysShortcutMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        FilterKeysSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "restore on disable");

        // An injected registry-write failure must state.Restore the saved original.
        bool failedWrite = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        FilterKeysSmokeCheck(failedWrite && state.Restores == 2, "failed write rollback");

        // Read-back mismatch follows the same rollback procedure.
        bool badReadback = false;
        try
        {
            await ExecuteFilterKeysShortcutMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("simulated wrong registry value"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        FilterKeysSmokeCheck(badReadback && state.Restores == 3, "readback rollback");
    }

    private static async Task RunFilterKeysFaultCasesAsync(FilterKeysSmokeState state)
    {
        await RunFilterKeysFaultCasesAAsync(state);
        await RunFilterKeysFaultCasesBAsync(state);
    }
}

