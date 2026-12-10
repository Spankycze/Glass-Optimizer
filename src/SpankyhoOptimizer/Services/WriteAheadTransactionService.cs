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

    private static async Task<FileStream> AcquireJournalGateAsync(
        string journalPath, CancellationToken token)
    {
        // One stable lock per transaction directory avoids accumulating a
        // permanent sidecar for every batch. Never unlink this shared gate:
        // a competing process might otherwise obtain a different file lock.
        string lockPath = Path.Combine(
            Path.GetDirectoryName(journalPath) ??
                throw new InvalidOperationException("Journal lock directory missing."),
            ".write-ahead.lock");
        long deadline = Environment.TickCount64 + 8000;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
    }

    public static async Task MarkAsync(
        WriteAheadTransaction tx, string state, string? detail = null)
    {
        if (state is not ("Committed" or "RolledBack" or "RollbackFailed" or
            "PendingRestart" or "Failed" or "Recovered" or "RecoveryFailed"))
            throw new ArgumentOutOfRangeException(nameof(state),
                "Transakci lze finalizovat pouze známým koncovým stavem.");
        string path = PathFor(tx.Id);
        await FinalizeJournalFileAsync(path, tx, state, detail,
            CancellationToken.None).ConfigureAwait(false);
        LogService.Info("transaction",
            $"WRITE_AHEAD_{state.ToUpperInvariant()} id={tx.Id} items={tx.Items.Length}");
        QueuePrune();
    }

    // Isolatable production file finalizer: tests can exercise real atomic
    // persistence in a private fixture directory, never the user journal.
    internal static async Task FinalizeJournalFileAsync(
        string path, WriteAheadTransaction tx, string state,
        string? detail, CancellationToken token)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        await using (await AcquireJournalGateAsync(path, token)
            .ConfigureAwait(false))
        {
            if (!File.Exists(path))
                throw new InvalidDataException(
                    "Původní transakční journal chybí: " + tx.Id);
            var current = ParseTransactionDocument(
                Path.GetFileName(path), await File.ReadAllTextAsync(path, token)
                    .ConfigureAwait(false));
            if (!MayFinalizeTransaction(tx, current, state, detail))
            {
                if (IsSameFinalization(tx, current, state, detail))
                    return; // Idempotent retry: do not rewrite stable outcome.
                throw new InvalidDataException(
                    "Transakční journal se od zahájení změnil; starý výsledek se nesmí přepsat: " +
                    tx.Id);
            }
            var updated = tx with { State = state, Detail = detail };
            await AtomicFileService.WriteTextAsync(
                path, JsonSerializer.Serialize(updated), token)
                .ConfigureAwait(false);
            var confirmed = ParseTransactionDocument(
                Path.GetFileName(path), await File.ReadAllTextAsync(path, token)
                    .ConfigureAwait(false));
            if (!IsSameFinalization(tx, confirmed, state, detail))
                throw new InvalidDataException(
                    "Finální stav transakčního journalu nebyl potvrzen zpětným čtením: " +
                    tx.Id);
        }
    }

    // Validate before attempting ANY recovery writes. A malformed JSON can
    // represent an interrupted mutation; treating it as "no pending work"
    // would silently hide a possibly altered Windows setting.
    internal static WriteAheadTransaction ParseTransactionDocument(
        string fileName, string json)
    {
        WriteAheadTransaction? tx;
        try { tx = JsonSerializer.Deserialize<WriteAheadTransaction>(json); }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Transakční záznam má neplatný JSON.", ex);
        }
        if (tx is null ||
            !string.Equals(Path.GetFileNameWithoutExtension(fileName),
                tx.Id, StringComparison.OrdinalIgnoreCase) ||
            tx.Items is null || tx.Items.Length > 512 ||
            tx.Items.Any(x => x is null ||
                string.IsNullOrWhiteSpace(x.Id) ||
                string.IsNullOrWhiteSpace(x.Name) ||
                string.IsNullOrWhiteSpace(x.Section)) ||
            tx.State is not ("Pending" or "Committed" or "RolledBack" or
                "RollbackFailed" or "PendingRestart" or "Failed" or
                "Recovered" or "RecoveryFailed"))
            throw new InvalidDataException(
                "Transakční záznam má neplatný identifikátor, stav nebo položky.");
        return tx;
    }

    public static WriteAheadTransaction[] Pending()
    {
        PruneTerminalHistory();
        if (!Directory.Exists(Root)) return Array.Empty<WriteAheadTransaction>();
        var pending = new List<WriteAheadTransaction>();
        int unreadable = 0;
        foreach (string file in Directory.EnumerateFiles(Root, "*.json"))
        {
            try
            {
                var tx = ParseTransactionDocument(
                    Path.GetFileName(file), File.ReadAllText(file));
                if (tx.State == "Pending") pending.Add(tx);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                UnauthorizedAccessException or JsonException or ArgumentException)
            {
                unreadable++;
                LogService.Error("transaction",
                    "WRITE_AHEAD_JOURNAL_UNREADABLE file=" +
                    Path.GetFileName(file) + " (no automatic writes)", ex);
            }
        }
        if (unreadable != 0)
            throw new InvalidDataException(
                "Nelze ověřit " + unreadable +
                " transakčních záznamů. Automatická obnova byla bezpečně zastavena.");
        return pending.OrderBy(x => x.CreatedUtc).ToArray();
    }

    // Read-only startup visibility: do not conceal unresolved operations
    // just because there are no more Pending records to attempt.
    // Read corrupt metadata as an alert, never as permission to recover.
    public static WriteAheadRecoveryAttention ReadRecoveryAttention()
    {
        if (!Directory.Exists(Root))
            return new WriteAheadRecoveryAttention(0, 0, 0, 0, 0, 0);
        int pending = 0, recoveryFailed = 0, rollbackFailed = 0;
        int failed = 0, pendingRestart = 0, unreadable = 0;
        foreach (string file in Directory.EnumerateFiles(Root, "*.json"))
        {
            try
            {
                string state = ParseTransactionDocument(
                    Path.GetFileName(file), File.ReadAllText(file)).State;
                switch (state)
                {
                    case "Pending": pending++; break;
                    case "RecoveryFailed": recoveryFailed++; break;
                    case "RollbackFailed": rollbackFailed++; break;
                    case "Failed": failed++; break;
                    case "PendingRestart": pendingRestart++; break;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                UnauthorizedAccessException or JsonException or ArgumentException)
            {
                unreadable++;
                LogService.Error("transaction",
                    "WRITE_AHEAD_ATTENTION_UNREADABLE file=" +
                    Path.GetFileName(file), ex);
            }
        }
        return new WriteAheadRecoveryAttention(
            pending, recoveryFailed, rollbackFailed,
            failed, pendingRestart, unreadable);
    }

    internal enum RecoveryAdmission
    {
        AlreadyOriginal,
        RestoreExactOwnedDword,
        PreserveUnownedValue
    }


}
