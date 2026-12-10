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
        return await RestoreAsyncPhase(batchId, token);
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