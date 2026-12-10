using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakBatchHistoryService
{
    public static async Task<string[]> RestoreAsync(string batchId, CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            List<TweakBatchRecord> all;
            TweakBatchRecord batch;
            // A restore can wait on per-tweak locks for minutes. The file lease
            // covers only the read/merge/write transactions; holding it across
            // the whole loop would stall or fail every other instance's
            // history reads and appends after its 60 s lease timeout.
            using (var readLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token))
            {
                Cache = null; // Serialize read/restore/bookkeeping with every other history writer.
                var (items, readable) = await ReadInternalAsync(token);
                if (!readable) return new[] { "Historie dávek není čitelná — návrat jsme nezapojili, aby se neztratila zbývající historie." };
                all = items;
                batch = all.FirstOrDefault(x => x.BatchId == batchId)!;
                if (batch == null) return new[] { "Batch nebyl nalezen." };
            }
            var errors = new List<string>();
            // Cancellation must not erase earlier verified progress or the
            // restore flags of items this attempt has not reached yet.
            var verified = batch.Items.Select(item => batch.Restored || item.Restored).ToArray();
            bool attempted = false;
            using var registryBatch = RegistryBatchScope.Begin();
            try
            {
                for (int itemIndex = batch.Items.Count - 1; itemIndex >= 0; itemIndex--)
                {
                    token.ThrowIfCancellationRequested();
                    attempted = true;
                    verified[itemIndex] = false;
                    var item = batch.Items[itemIndex];
                    var tweak = Resolve(item.Id);
                    if (tweak == null) { errors.Add(item.Name + ": definice tweaku nenalezena."); continue; }
                    try
                    {
                        await tweak.SetAsync(item.Previous, token);
                        bool actual = await (tweak.VerifyAsync ?? tweak.DetectAsync)(token);
                        if (actual != item.Previous)
                            errors.Add(item.Name + ": návrat nebyl potvrzen read-backem.");
                        else
                            verified[itemIndex] = true;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex) { errors.Add(item.Name + ": " + ex.Message); }
                }
            }
            finally
            {
                if (attempted)
                {
                    try
                    {
                        // Re-read under the lease: batches another instance
                        // appended while tweaks were restoring survive, and the
                        // verified flags merge onto the current file contents.
                        using var writeLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, CancellationToken.None);
                        Cache = null;
                        var (current, freshReadable) = await ReadInternalAsync(CancellationToken.None);
                        int index = current.FindIndex(x => x.BatchId == batchId);
                        if (freshReadable && index >= 0 && current[index].Items.Count == batch.Items.Count)
                        {
                            current[index] = MarkBatchRestoreResults(current[index], verified);
                            // Only bookkeeping is non-cancellable, never the tweaks.
                            await AtomicFileService.WriteTextAsync(PathName, JsonSerializer.Serialize(current, OptimizerJsonContext.Default.ListTweakBatchRecord), CancellationToken.None);
                            Cache = new List<TweakBatchRecord>(current);
                            CacheWriteUtc = File.GetLastWriteTimeUtc(PathName);
                            OverviewCached = null;
                        }
                        else
                        {
                            LogService.Info("history", $"TWEAK_RESTORE_BOOKKEEPING_SKIPPED batch={batchId} readable={freshReadable} present={index >= 0}");
                        }
                    }
                    catch (Exception ex)
                    {
                        // The system changes already happened; losing only the
                        // restore flags must not replace the real result error.
                        LogService.Error("history", "TWEAK_RESTORE_BOOKKEEPING_FAILED restoreFlagsNotSaved=true", ex);
                    }
                }
            }
            return errors.ToArray();
        }
        finally { Gate.Release(); }
    }

    public static async Task<string?> RestoreItemAsync(string batchId, string tweakId, CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            TweakBatchItem item;
            TweakDefinition tweak;
            // The lease spans only the short read; the tweak restore below can
            // block on locks for much longer than another instance's 60 s
            // history-lease timeout may tolerate.
            using (var readLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token))
            {
                Cache = null; // Serialize read/restore/bookkeeping with every other history writer.
                var (all, readable) = await ReadInternalAsync(token);
                if (!readable) return "Historie dávek není čitelná — návrat jsme nezapojili, aby se neztratila zbývající historie.";
                int batchIndex = all.FindIndex(x => x.BatchId == batchId);
                if (batchIndex < 0) return "Batch nebyl nalezen.";
                var batch = all[batchIndex];
                int itemIndex = batch.Items.ToList().FindIndex(x => x.Id.Equals(tweakId, StringComparison.OrdinalIgnoreCase));
                if (itemIndex < 0) return "Položka nebyla nalezena.";
                item = batch.Items[itemIndex];
                var resolved = Resolve(item.Id);
                if (resolved == null) return item.Name + ": definice tweaku nenalezena.";
                tweak = resolved;
            }
            try
            {
                using var registryBatch = RegistryBatchScope.Begin();
                await tweak.SetAsync(item.Previous, token);
                bool actual = await (tweak.VerifyAsync ?? tweak.DetectAsync)(token);
                if (actual != item.Previous) return item.Name + ": návrat nebyl potvrzen read-backem.";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { return item.Name + ": " + ex.Message; }
            try
            {
                // Re-read under the lease so concurrent appends survive. A
                // verified system change still needs its journal commit even
                // if the caller cancels after read-back has completed.
                using var writeLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, CancellationToken.None);
                Cache = null;
                var (current, freshReadable) = await ReadInternalAsync(CancellationToken.None);
                int currentBatch = current.FindIndex(x => x.BatchId == batchId);
                if (freshReadable && currentBatch >= 0)
                {
                    var records = current[currentBatch].Items.ToArray();
                    int currentIndex = Array.FindIndex(records, x => x.Id.Equals(tweakId, StringComparison.OrdinalIgnoreCase));
                    if (currentIndex >= 0)
                    {
                        records[currentIndex] = records[currentIndex] with { Restored = true };
                        bool[] restoreFlags = Array.ConvertAll(records, static x => x.Restored);
                        bool allRestored = RustNativeCore.TrySummarizeTweakBatchRestore(restoreFlags, out var summary)
                            ? summary.CompletelyRestored != 0
                            : records.All(x => x.Restored);
                        current[currentBatch] = current[currentBatch] with { Items = records, Restored = allRestored };
                        await AtomicFileService.WriteTextAsync(PathName, JsonSerializer.Serialize(current, OptimizerJsonContext.Default.ListTweakBatchRecord), CancellationToken.None);
                        Cache = new List<TweakBatchRecord>(current);
                        CacheWriteUtc = File.GetLastWriteTimeUtc(PathName);
                        OverviewCached = null;
                    }
                }
                else
                {
                    LogService.Info("history", $"TWEAK_ITEM_RESTORE_BOOKKEEPING_SKIPPED batch={batchId} item={tweakId} readable={freshReadable}");
                }
            }
            catch (Exception ex)
            {
                // The registry change already succeeded; losing only the
                // restore flag must not be reported as a failed restore.
                LogService.Error("history", "TWEAK_ITEM_RESTORE_BOOKKEEPING_FAILED restoreFlagNotSaved=true", ex);
            }
            return null;
        }
        finally { Gate.Release(); }
    }


}
