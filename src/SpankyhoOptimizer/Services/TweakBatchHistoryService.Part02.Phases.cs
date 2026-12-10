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

    public static async Task<string[]> RestoreAsyncPhase(string batchId, CancellationToken token)
    {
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
}
