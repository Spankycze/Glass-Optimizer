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

public static partial class WriteAheadTransactionService
{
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
}
