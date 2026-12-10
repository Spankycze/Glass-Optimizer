using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

// TechnicalTarget is retained in new journals to reject an ID reused for a
// different Windows setting after a catalog upgrade. Old journals remain
// readable and are still subject to conservative native-state admission.
public sealed record WriteAheadTweakItem(
    string Id, string Name, string Section, bool Previous, bool Target,
    string? TechnicalTarget = null);
public sealed record WriteAheadTransaction(string Id, DateTimeOffset CreatedUtc, string State, WriteAheadTweakItem[] Items, string? Detail = null);
public sealed record WriteAheadRecoveryAttention(
    int Pending, int RecoveryFailed, int RollbackFailed,
    int Failed, int PendingRestart, int Unreadable)
{
    public int Total => Pending + RecoveryFailed + RollbackFailed +
        Failed + PendingRestart + Unreadable;
}

public static partial class WriteAheadTransactionService
{
    private static string Root => Path.Combine(LogService.Root, "transactions");
    private static string PathFor(string id) => Path.Combine(Root, id + ".json");
    private const int MaxTerminalHistory = 48;
    private static readonly TimeSpan TerminalRetention = TimeSpan.FromDays(14);
    private static int _pruneQueued;

    // Only fully verified terminal outcomes are eligible for automatic
    // retention pruning. A failed/incomplete recovery record is evidence
    // for human reconciliation and must never be removed by a count cap.
    internal static bool CanPruneTransactionState(string? state) =>
        state is "Committed" or "RolledBack" or "Recovered";

    internal static bool NeedsManualTransactionReview(string? state) =>
        state is "RecoveryFailed" or "RollbackFailed" or "Failed" or
            "PendingRestart";

    // Pure, production-used retention decision. The ordinal counts ONLY
    // successful terminal records; unresolved records never consume the cap.
    internal static bool MayPruneTransaction(
        WriteAheadTransaction tx, int successfulOrdinal, DateTimeOffset now) =>
        CanPruneTransactionState(tx.State) &&
        (successfulOrdinal >= MaxTerminalHistory ||
         now - tx.CreatedUtc > TerminalRetention);

    private static void QueuePrune()
    {
        if (Interlocked.Exchange(ref _pruneQueued, 1) != 0) return;
        _ = Task.Run(() =>
        {
            try { PruneTerminalHistory(); }
            finally { Volatile.Write(ref _pruneQueued, 0); }
        });
    }

    private static void PruneTerminalHistory()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            var now = DateTimeOffset.UtcNow;
            var terminal = new List<(string File, WriteAheadTransaction Tx)>();
            foreach (string file in Directory.EnumerateFiles(Root, "*.json"))
            {
                try
                {
                    var tx = ParseTransactionDocument(
                        Path.GetFileName(file), File.ReadAllText(file));
                    if (!CanPruneTransactionState(tx.State))
                        continue;
                    terminal.Add((file, tx));
                }
                catch { }
            }

            var ordered = terminal.OrderByDescending(x => x.Tx.CreatedUtc).ToArray();
            for (int i = 0; i < ordered.Length; i++)
            {
                var entry = ordered[i];
                if (!MayPruneTransaction(entry.Tx, i, now)) continue;
                try { File.Delete(entry.File); } catch { }
            }
        }
        catch (Exception ex) { LogService.Error("transaction", "Transaction history prune failed", ex); }
    }

    // The engine passes the user-confirmed immutable intent snapshot here.
    // Never read mutable Current/Pending again after waiting for preflight.
    internal static async Task<WriteAheadTransaction> BeginItemsAsync(
        IEnumerable<WriteAheadTweakItem> frozenItems, CancellationToken token = default)
    {
        // Keep retention pruning off the latency-critical Apply path.
        // Terminal history is pruned after MarkAsync and during recovery/startup scans.
        var items = frozenItems.ToArray();
        var tx = new WriteAheadTransaction(ErrorService.NewCorrelationId(), DateTimeOffset.UtcNow, "Pending", items);
        Directory.CreateDirectory(Root);
        await AtomicFileService.WriteTextAsync(PathFor(tx.Id), JsonSerializer.Serialize(tx), token).ConfigureAwait(false);
        LogService.Info("transaction", $"WRITE_AHEAD_BEGIN id={tx.Id} items={items.Length}");
        return tx;
    }
    // Do not allow an old completion callback to replace a newer journal
    // decision. The same lock file is shared by all cooperative processes
    // across the entire verify/write/readback sequence.
    internal static bool MayFinalizeTransaction(
        WriteAheadTransaction expected, WriteAheadTransaction current,
        string requestedState, string? requestedDetail)
    {
        if (!string.Equals(expected.Id, current.Id, StringComparison.OrdinalIgnoreCase) ||
            expected.CreatedUtc != current.CreatedUtc ||
            expected.Items is null || current.Items is null ||
            !expected.Items.SequenceEqual(current.Items))
            return false;
        return requestedState is not ("Pending" or "") &&
            current.State == "Pending" && expected.State == "Pending" &&
            string.Equals(current.Detail, expected.Detail, StringComparison.Ordinal);
    }

    internal static bool IsSameFinalization(
        WriteAheadTransaction expected, WriteAheadTransaction current,
        string requestedState, string? requestedDetail) =>
        string.Equals(expected.Id, current.Id, StringComparison.OrdinalIgnoreCase) &&
        expected.CreatedUtc == current.CreatedUtc &&
        expected.Items is not null && current.Items is not null &&
        expected.Items.SequenceEqual(current.Items) &&
        expected.State == "Pending" &&
        current.State == requestedState &&
        string.Equals(current.Detail, requestedDetail, StringComparison.Ordinal);


    internal enum RecoveryAdmission
    {
        AlreadyOriginal,
        RestoreExactOwnedDword,
        PreserveUnownedValue
    }


}
