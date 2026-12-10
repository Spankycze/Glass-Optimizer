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
    public static async Task<int> RecoverPendingAsync(CancellationToken token = default)
    {
        var pending = Pending();
        if (pending.Length == 0) return 0;
        var all = ReadJournalRecoverySnapshot();
        if (!MatchesPendingRecoverySnapshot(pending, all))
            throw new InvalidDataException(
                "Transakční journal se během přípravy obnovy změnil; " +
                "bezpečná automatická obnova byla zastavena.");
        var definitions = SystemStateSnapshotService.BuildAllTweaks()
            .ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        // Conflicted batches are marked as RecoveryFailed without invoking
        // the Windows provider. Other independent batches remain recoverable.
        int recovered = 0;
        foreach (var tx in pending)
        {
            token.ThrowIfCancellationRequested();
            string? conflict = FindRecoveryJournalConflict(tx, all);
            if (conflict is not null)
            {
                await MarkAsync(tx, "RecoveryFailed", conflict)
                    .ConfigureAwait(false);
                LogService.Error("transaction",
                    "WRITE_AHEAD_RECOVERY_CONFLICT id=" + tx.Id + " " + conflict);
                continue;
            }
            recovered += await RecoverTransactionsAsync(
                new[] { tx }, definitions,
                static (t, ct) => (t.VerifyAsync ?? t.DetectAsync)(ct),
                static t => HasExactAppliedDword(t),
                static (t, ct) => HasExactBackedUpOriginalAsync(t, ct),
                static (t, enabled, ct) => t.SetAsync(enabled, ct),
                static (tx1, state, detail, ct) => MarkAsync(tx1, state, detail),
                token).ConfigureAwait(false);
        }
        return recovered;
    }

    // Shared production transaction finalizer. Journal failure cannot be
    // reported as a completed recovery, and a replay can safely verify an
    // already restored original before persisting the final outcome.
    internal static async Task<int> RecoverTransactionsAsync(
        IReadOnlyList<WriteAheadTransaction> pending,
        IReadOnlyDictionary<string, TweakDefinition> definitions,
        Func<TweakDefinition, CancellationToken, Task<bool>> readCurrent,
        Func<TweakDefinition, bool> matchesApplied,
        Func<TweakDefinition, CancellationToken, Task<bool>> matchesOriginal,
        Func<TweakDefinition, bool, CancellationToken, Task> restore,
        Func<WriteAheadTransaction, string, string?, CancellationToken, Task> persist,
        CancellationToken token)
    {
        int recovered = 0;
        foreach (var tx in pending)
        {
            token.ThrowIfCancellationRequested();
            var errors = await RecoverOneTransactionAsync(
                tx, definitions, readCurrent, matchesApplied,
                matchesOriginal, restore, token).ConfigureAwait(false);
            string state = errors.Count == 0 ? "Recovered" : "RecoveryFailed";
            string detail = errors.Count == 0
                ? "Verified after interrupted apply" : string.Join(" | ", errors);

            try
            {
                token.ThrowIfCancellationRequested();
                await persist(tx, state, detail, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // The Pending record must remain retryable if its final state
                // could not be durably recorded. Do not count it as recovered.
                LogService.Error("transaction",
                    $"WRITE_AHEAD_FINALIZE_FAIL id={tx.Id} intended={state}", ex);
                throw;
            }
            if (errors.Count == 0) recovered++;
            else
                LogService.Error("transaction",
                    $"WRITE_AHEAD_RECOVERY_FAIL id={tx.Id} errors={errors.Count}");
        }
        return recovered;
    }

    // The production coordinator and isolated tests use the exact same
    // recovery flow. Its dependencies are explicit: fake providers can
    // simulate a power loss, registry drift, failed restore or cancellation
    // without ever opening the Windows registry.
    internal static async Task<List<string>> RecoverOneTransactionAsync(
        WriteAheadTransaction tx,
        IReadOnlyDictionary<string, TweakDefinition> definitions,
        Func<TweakDefinition, CancellationToken, Task<bool>> readCurrent,
        Func<TweakDefinition, bool> matchesApplied,
        Func<TweakDefinition, CancellationToken, Task<bool>> matchesOriginal,
        Func<TweakDefinition, bool, CancellationToken, Task> restore,
        CancellationToken token)
    {
        var errors = new List<string>();
        foreach (var item in tx.Items.Reverse())
        {
            token.ThrowIfCancellationRequested();
            if (!definitions.TryGetValue(item.Id, out var tweak))
            {
                errors.Add(item.Id + ": definice nenalezena");
                continue;
            }
            try
            {
                bool before = await readCurrent(tweak, token).ConfigureAwait(false);
                bool exactApplied = !item.Previous && item.Target && before &&
                    matchesApplied(tweak);
                RecoveryAdmission plan = PlanRecovery(item, tweak, before, exactApplied);
                switch (plan)
                {
                    case RecoveryAdmission.AlreadyOriginal:
                        // A Boolean OFF is not proof of the exact first-original.
                        if (!await matchesOriginal(tweak, token).ConfigureAwait(false))
                            errors.Add(item.Id +
                                ": logický stav souhlasí, ale původní registr a záloha se neshodují; automatické potvrzení odmítnuto.");
                        continue;
                    case RecoveryAdmission.PreserveUnownedValue:
                        errors.Add(item.Id +
                            ": stav nebo cíl se od posledního běhu změnil; " +
                            "automatická obnova odmítnuta, Windows ponechán beze změny.");
                        continue;
                    case RecoveryAdmission.RestoreExactOwnedDword:
                        token.ThrowIfCancellationRequested();
                        // Native provider also checks the applied signature
                        // immediately before mutation. Never bypass ownership.
                        if (!matchesApplied(tweak))
                            throw new InvalidOperationException(
                                "Registry hodnota se před obnovou změnila.");
                        await restore(tweak, item.Previous, token).ConfigureAwait(false);
                        bool actual = await readCurrent(tweak, token).ConfigureAwait(false);
                        if (actual != item.Previous ||
                            !await matchesOriginal(tweak, token).ConfigureAwait(false))
                            errors.Add(item.Id +
                                ": původní registry hodnota nebo její typ nebyly obnoveny podle zálohy.");
                        break;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(item.Id + ": " + ex.GetBaseException().Message);
            }
        }
        return errors;
    }

    internal static async Task RunPersistenceSmokeAsync(CancellationToken token = default)
    {
        Directory.CreateDirectory(Root);
        string id = "smoke-" + Guid.NewGuid().ToString("N");
        var tx = new WriteAheadTransaction(id, DateTimeOffset.UtcNow, "Pending", Array.Empty<WriteAheadTweakItem>());
        string path = PathFor(id);
        try
        {
            await AtomicFileService.WriteTextAsync(path, JsonSerializer.Serialize(tx), token).ConfigureAwait(false);
            if (!Pending().Any(x => x.Id == id))
                throw new InvalidOperationException("Write-ahead Pending transaction was not persisted.");
            await MarkAsync(tx, "Committed", "smoke").ConfigureAwait(false);
            if (Pending().Any(x => x.Id == id))
                throw new InvalidOperationException("Committed transaction remained pending.");

            string oldDoneId = "retention-done-" + Guid.NewGuid().ToString("N");
            string oldPendingId = "retention-pending-" + Guid.NewGuid().ToString("N");
            string oldDonePath = PathFor(oldDoneId);
            string oldPendingPath = PathFor(oldPendingId);
            var oldUtc = DateTimeOffset.UtcNow - TimeSpan.FromDays(45);
            try
            {
                var oldDone = new WriteAheadTransaction(oldDoneId, oldUtc, "Committed", Array.Empty<WriteAheadTweakItem>());
                var oldPending = new WriteAheadTransaction(oldPendingId, oldUtc, "Pending", Array.Empty<WriteAheadTweakItem>());
                await AtomicFileService.WriteTextAsync(oldDonePath, JsonSerializer.Serialize(oldDone), token).ConfigureAwait(false);
                await AtomicFileService.WriteTextAsync(oldPendingPath, JsonSerializer.Serialize(oldPending), token).ConfigureAwait(false);

                var pendingAfterPrune = Pending();
                if (File.Exists(oldDonePath))
                    throw new InvalidOperationException("Expired terminal transaction was not pruned.");
                if (!File.Exists(oldPendingPath) || !pendingAfterPrune.Any(x => x.Id == oldPendingId))
                    throw new InvalidOperationException("Pending recovery transaction was incorrectly pruned.");
            }
            finally
            {
                try { File.Delete(oldDonePath); } catch { }
                try { File.Delete(oldPendingPath); } catch { }
            }

            LogService.Info("transaction", "WRITE_AHEAD_TRANSACTION_SMOKE_OK retention=verified");
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }
}
