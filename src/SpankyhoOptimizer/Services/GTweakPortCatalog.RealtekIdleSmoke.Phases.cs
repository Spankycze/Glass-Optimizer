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
        // 5. Backup failure stops before the very first write.
        int priorApplies = state.Applies, priorRestores = state.Restored.Count;
        bool backupFault = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true,
                _ => throw new IOException("backup file not writable"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        RealtekIdleSmokeRequire(backupFault && priorApplies == state.Applies && priorRestores == state.Restored.Count,
            "backup persist failed closed");

        // 6. OFF attempts state.All 3 originals even when first fails and second missing.
        bool independent = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(false, state.Capture, state.Apply, (i, _) =>
            {
                state.Restored.Add(i);
                if (i == 0) throw new IOException("first restore failed");
                return Task.FromResult(i != 1);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { independent = ex.InnerExceptions.Count == 2; }
        RealtekIdleSmokeRequire(independent && state.Restored.SequenceEqual(state.All), "independent restoration");
        state.Restored.Clear();

        // 7. A cancellation after the first simulated write still restores state.All.
        using var mid = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture, _ =>
            {
                mid.Cancel();
                return Task.CompletedTask;
            }, state.Restore, mid.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        RealtekIdleSmokeRequire(cancelled && state.Restored.SequenceEqual(state.All), "cancellation rollback");
        state.Restored.Clear();

        // 8. Failure during enable with missing backup surfaces both failures.
        bool missingOriginal = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new IOException("write failed"),
                (i, _) => Task.FromResult(i != 2), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            missingOriginal = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RealtekIdleSmokeRequire(missingOriginal, "missing original surfaced");

        // 9. Rollback exception is retained alongside original write error.
        bool compounded = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("binary mismatch"),
                (i, _) => i == 0
                    ? Task.FromException<bool>(new IOException("restore fault"))
                    : Task.FromResult(true), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compounded = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is InvalidDataException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        RealtekIdleSmokeRequire(compounded, "compound errors");

        // 10. Pre-cancelled enable cannot state.Capture or state.Apply changes.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int previousCaptures = state.Backups;
        bool preCancel = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(true, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancel = true; }
        RealtekIdleSmokeRequire(preCancel && state.Backups == previousCaptures && state.Applies == priorApplies,
            "pre-cancel enable");

        // 11. Pre-cancelled OFF cannot state.Restore or mutate Windows.
        bool preCancelOff = false;
        try
        {
            await ExecuteRealtekIdleMutationAsync(false, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preCancelOff = true; }
        RealtekIdleSmokeRequire(preCancelOff && state.Restored.Count == 0, "pre-cancel OFF");
    }
}

