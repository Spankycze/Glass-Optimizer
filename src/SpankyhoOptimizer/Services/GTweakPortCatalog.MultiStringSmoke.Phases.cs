using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void MultiStringSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("MULTISTRING_SMOKE_FAIL: " + scenario);
    }

    private static void CheckMultiStringDefinitionCase()
    {
        // 1. Both existing presets keep stable IDs and expose exact revert.
        var scrollbar = ScrollbarMetricsPreset();
        var caption = WindowMetricsPreset();
        MultiStringSmokeCheck(scrollbar.Id == "gt.ui.scrollbarsize" &&
              caption.Id == "gt.ui.windowmetrics" &&
              scrollbar.Section == "ui" && caption.Section == "ui" &&
              !scrollbar.Recommended && !caption.Recommended &&
              scrollbar.RevertAsync is not null && caption.RevertAsync is not null &&
              scrollbar.RevertMode == "Explicit" && caption.RevertMode == "Explicit" &&
              !scrollbar.RequiresAdmin && !caption.RequiresAdmin &&
              scrollbar.RestartRequired && caption.RestartRequired,
              "catalog metadata");
    }

    private sealed class MultiStringSmokeState
    {
        internal int Backups { get; set; }
        internal int Writes { get; set; }
        internal List<int> Restored { get; set; } = new();
        internal int[] Both { get; set; } = new[] { 0, 1 };
        internal int OldWrites { get; set; }
        internal int OldBackups { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<int, CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static MultiStringSmokeState CreateMultiStringSmokeState()
    {
        var state = new MultiStringSmokeState();
        state.Capture = _ =>
        {
            state.Backups++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = (index, token) =>
        {
            MultiStringSmokeCheck(!token.IsCancellationRequested, "cancelled restore token");
            state.Restored.Add(index);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunMultiStringMutationCasesAsync(MultiStringSmokeState state)
    {
        // 2. Successful ON captures before a single grouped mutation.
        await ExecuteMultiStringMutationAsync(true, 2, state.Capture, state.Write, state.Restore, CancellationToken.None);
        MultiStringSmokeCheck(state.Backups == 1 && state.Writes == 1 && state.Restored.Count == 0, "enable");

        // 3. OFF restores exact originals; no new captures or state.Writes.
        await ExecuteMultiStringMutationAsync(false, 2, state.Capture, state.Write, state.Restore, CancellationToken.None);
        MultiStringSmokeCheck(state.Backups == 1 && state.Writes == 1 && state.Restored.SequenceEqual(state.Both), "disable");
        state.Restored.Clear();

        // 4. Failed second state.Write rolls back state.Both originals.
        bool writeError = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture,
                _ => throw new IOException("injected second registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        MultiStringSmokeCheck(writeError && state.Restored.SequenceEqual(state.Both), "partial write rollback");
        state.Restored.Clear();

        // 5. Wrong readback of REG_SZ type/value restores state.Both.
        bool mismatch = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2, state.Capture,
                _ => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { mismatch = true; }
        MultiStringSmokeCheck(mismatch && state.Restored.SequenceEqual(state.Both), "readback rollback");
        state.Restored.Clear();

        // 6. Backup failure prevents ANY state.Write.
        state.OldWrites = state.Writes;
        bool captureFailure = false;
        try
        {
            await ExecuteMultiStringMutationAsync(true, 2,
                _ => throw new IOException("injected backup persistence failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureFailure = true; }
        MultiStringSmokeCheck(captureFailure && state.Writes == state.OldWrites && state.Restored.Count == 0,
              "backup must precede first write");

        // 7. Restore all originals even if the first state.Restore throws and second
        // value has no saved backup.
        bool restoreFailure = false;
        try
        {
            await ExecuteMultiStringMutationAsync(false, 2, state.Capture, state.Write,
                (index, _) =>
                {
                    state.Restored.Add(index);
                    if (index == 0) throw new IOException("injected restore failure");
                    return Task.FromResult(false);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { restoreFailure = ex.InnerExceptions.Count == 2; }
        MultiStringSmokeCheck(restoreFailure && state.Restored.SequenceEqual(state.Both), "independent restores");
        state.Restored.Clear();
    }
}

