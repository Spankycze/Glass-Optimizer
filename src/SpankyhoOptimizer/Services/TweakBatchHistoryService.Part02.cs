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

    private static async Task<(List<TweakBatchRecord> Items, bool Readable)> ReadInternalAsync(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(PathName))
            {
                Cache = null;
                OverviewCached = null;
                return (new(), true);
            }
            DateTime writeUtc = File.GetLastWriteTimeUtc(PathName);
            if (Cache != null && writeUtc == CacheWriteUtc) return (new List<TweakBatchRecord>(Cache), true);
            OverviewCached = null;
            string json = await File.ReadAllTextAsync(PathName, token);
            var loaded = JsonSerializer.Deserialize(json, OptimizerJsonContext.Default.ListTweakBatchRecord) ?? new();

            bool sanitized = false;
            var cleaned = new List<TweakBatchRecord>(loaded.Count);
            foreach (var batch in loaded)
            {
                var items = batch.Items
                    .Where(item => !IsSyntheticItem(item))
                    .ToArray();

                if (items.Length != batch.Items.Count)
                    sanitized = true;
                if (items.Length == 0)
                {
                    sanitized = true;
                    continue;
                }

                cleaned.Add(items.Length == batch.Items.Count ? batch : batch with { Items = items });
            }

            if (sanitized)
            {
                await AtomicFileService.WriteTextAsync(
                    PathName,
                    JsonSerializer.Serialize(cleaned, OptimizerJsonContext.Default.ListTweakBatchRecord),
                    token).ConfigureAwait(false);
                loaded = cleaned;
                writeUtc = File.GetLastWriteTimeUtc(PathName);
                LogService.Info("history", $"TWEAK_HISTORY_SANITIZED removedSynthetic=true remaining={loaded.Count}");
            }

            Cache = new List<TweakBatchRecord>(loaded);
            CacheWriteUtc = writeUtc;
            return (loaded, true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (JsonException)
        {
            // Malformed JSON is quarantined by the shared helper (it logs the
            // snapshot name) so the corrupt bytes stay recoverable; only then
            // may a fresh journal replace them.
            _ = SelfHealingJsonService.ReadOrDefault(
                PathName, () => new List<TweakBatchRecord>(),
                OptimizerJsonContext.Default.ListTweakBatchRecord, "history");
            if (File.Exists(PathName)) return (new(), false);
            Cache = null;
            OverviewCached = null;
            return (new(), true);
        }
        catch (Exception ex)
        {
            // A file that exists but cannot be read is not "no history". An
            // empty list here would let the next write replace the journal and
            // silently destroy every batch the user could still restore.
            OverviewCached = null;
            LogService.Error("history", "TWEAK_HISTORY_READ_FAILED preserve=true", ex);
            return (new(), false);
        }
    }

    private static int ClampLimit(int requested) =>
        RustNativeCore.TryClampTweakHistoryLimit(requested, out int clamped)
            ? clamped
            : Math.Max(1, requested);

    private static int GetRetentionKeepCount(int totalCount, int maxBatches) =>
        RustNativeCore.TryGetTweakHistoryRetentionKeepCount(totalCount, maxBatches, out int keep)
            ? keep
            : Math.Min(Math.Max(0, totalCount), maxBatches <= 0 ? 120 : maxBatches);

    private static bool IsSyntheticItem(TweakBatchItem item) =>
        RustNativeCore.TryIsSyntheticTweakHistoryItem(item.Section, item.Id, out bool synthetic)
            ? synthetic
            : item.Section.Equals("smoke", StringComparison.OrdinalIgnoreCase) ||
              item.Id.StartsWith("smoke.", StringComparison.OrdinalIgnoreCase);

    private static bool GetEffectiveState(bool batchRestored, TweakBatchItem item) =>
        RustNativeCore.TryGetTweakHistoryEffectiveState(
            batchRestored, item.Restored, item.Previous, item.Applied, out bool effective)
            ? effective
            : (batchRestored || item.Restored) ? item.Previous : item.Applied;

    private static bool CanReuseOverviewCache(DateTime stamp, int maxRecent, int maxBatches)
    {
        var probe = new RustNativeCore.OverviewCacheProbeNative
        {
            ObservedWriteUtcTicks = stamp.Ticks,
            CachedOverviewWriteUtcTicks = OverviewCachedWriteUtc.Ticks,
            CachedListWriteUtcTicks = CacheWriteUtc.Ticks,
            RequestedMaxRecent = maxRecent,
            CachedMaxRecent = OverviewCachedRecent,
            RequestedMaxBatches = maxBatches,
            CachedMaxBatches = OverviewCachedBatches,
            HasOverviewCache = (byte)(OverviewCached != null ? 1 : 0),
            HasListCache = (byte)(Cache != null ? 1 : 0)
        };
        if (RustNativeCore.TryCanReuseTweakHistoryOverviewCache(in probe, out bool reusable))
            return reusable;
        return OverviewCached != null && Cache != null &&
               stamp == OverviewCachedWriteUtc && stamp == CacheWriteUtc &&
               maxRecent == OverviewCachedRecent && maxBatches == OverviewCachedBatches;
    }

    private static void ProjectBatchExpectedStates(
        TweakBatchRecord batch,
        Dictionary<string, bool> latest)
    {
        foreach (var item in batch.Items)
        {
            if (IsSyntheticItem(item))
                continue;
            if (latest.ContainsKey(item.Id)) continue;
            latest[item.Id] = GetEffectiveState(batch.Restored, item);
        }
    }

    private static TweakDefinition? Resolve(string id) => Resolver.Value.GetValueOrDefault(id);

    private static Dictionary<string, TweakDefinition> BuildResolver()
    {
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in CatalogService.EnumerateTweakSources())
        {
            foreach (var tweak in CatalogService.GetTweaks(source.Section, source.Sub))
                map.TryAdd(tweak.Id, tweak);
        }
        return map;
    }
}
