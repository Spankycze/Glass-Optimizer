using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record TweakBatchItem(string Id, string Name, string Section, bool Previous, bool Applied, bool Restored = false);
public sealed record TweakBatchRecord(string BatchId, DateTimeOffset Time, string Area, IReadOnlyList<TweakBatchItem> Items, bool Restored = false);
public sealed record TweakBatchOverviewSnapshot(TweakBatchRecord[] Recent, IReadOnlyDictionary<string, bool> ExpectedStates);

public static class TweakBatchHistoryService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static List<TweakBatchRecord>? Cache;
    private static DateTime CacheWriteUtc;
    // Derived Overview state is immutable until the on-disk history changes.
    // Avoid repeatedly sorting/merging up to 120 batches on every navigation.
    private static TweakBatchOverviewSnapshot? OverviewCached;
    private static DateTime OverviewCachedWriteUtc;
    private static int OverviewCachedRecent;
    private static int OverviewCachedBatches;
    private static string PathName => Path.Combine(LogService.Root, "tweak-batches.json");

    public static async Task WarmAsync(CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            using var fileLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token);
            _ = await ReadInternalAsync(token);
        }
        finally { Gate.Release(); }
    }

    public static async Task AddAsync(string area, IEnumerable<TweakBatchItem> items, CancellationToken token = default)
    {
        var list = items.ToArray();
        if (list.Length == 0) return;
        await Gate.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(LogService.Root);
            using var fileLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token);
            Cache = null; // A modifying transaction always starts from current disk contents.
            var (all, readable) = await ReadInternalAsync(token);
            if (!readable) return;
            all.Insert(0, new TweakBatchRecord(ErrorService.NewCorrelationId(), DateTimeOffset.Now, area, list));
            int keepCount = GetRetentionKeepCount(all.Count, 120);
            if (all.Count > keepCount) all.RemoveRange(keepCount, all.Count - keepCount);
            await AtomicFileService.WriteTextAsync(PathName, JsonSerializer.Serialize(all, OptimizerJsonContext.Default.ListTweakBatchRecord), token);
            Cache = new List<TweakBatchRecord>(all);
            CacheWriteUtc = File.GetLastWriteTimeUtc(PathName);
            OverviewCached = null;
        }
        finally { Gate.Release(); }
    }

    public static async Task<TweakBatchRecord[]> ReadRecentAsync(int max = 40, CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            // Reads may sanitize/quarantine old data, so they share the writer lease.
            using var fileLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token);
            return (await ReadInternalAsync(token)).Items.Take(ClampLimit(max)).ToArray();
        }
        finally { Gate.Release(); }
    }

    public static async Task<IReadOnlyDictionary<string, bool>> ReadLatestExpectedStatesAsync(
        int maxBatches = 120,
        CancellationToken token = default)
    {
        var snapshot = await ReadOverviewSnapshotAsync(1, maxBatches, token).ConfigureAwait(false);
        return snapshot.ExpectedStates;
    }

    public static async Task<TweakBatchOverviewSnapshot> ReadOverviewSnapshotAsync(
        int maxRecent = 4,
        int maxBatches = 120,
        CancellationToken token = default)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var fileLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token);
            token.ThrowIfCancellationRequested();
            maxRecent = ClampLimit(maxRecent);
            maxBatches = ClampLimit(maxBatches);
            // One metadata check replaces a file read + list clone + sort +
            // dictionary merge when Overview is revisited with unchanged history.
            DateTime stamp = File.GetLastWriteTimeUtc(PathName);
            if (CanReuseOverviewCache(stamp, maxRecent, maxBatches))
                return OverviewCached!;

            var all = (await ReadInternalAsync(token).ConfigureAwait(false)).Items;
            var recent = all.Take(maxRecent).ToArray();
            var latest = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            int takeBatches = Math.Min(all.Count, maxBatches);
            int[]? rentedIndices = takeBatches > 128 ? new int[takeBatches] : null;
            Span<int> orderedIndices = rentedIndices is not null
                ? rentedIndices
                : stackalloc int[Math.Max(1, takeBatches)];

            if (takeBatches > 0 && RustNativeCore.TryOrderTweakHistoryBatchesDesc(
                    all, maxBatches, orderedIndices, out int orderedCount))
            {
                for (int i = 0; i < orderedCount; i++)
                {
                    var batch = all[orderedIndices[i]];
                    ProjectBatchExpectedStates(batch, latest);
                }
            }
            else
            {
                foreach (var batch in all.Take(maxBatches).OrderByDescending(x => x.Time))
                    ProjectBatchExpectedStates(batch, latest);
            }

            var result = new TweakBatchOverviewSnapshot(recent,
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, bool>(latest));
            OverviewCached = result;
            OverviewCachedWriteUtc = CacheWriteUtc;
            OverviewCachedRecent = maxRecent;
            OverviewCachedBatches = maxBatches;
            return result;
        }
        finally { Gate.Release(); }
    }

    // Read-only regression and same-host A/B. Two changing parameter caps force
    // equivalent recomputations without modifying the user's history file.
    internal static async Task<string> RunOverviewSnapshotCacheSmokeAsync(CancellationToken token = default)
    {
        var first = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
        var warm = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
        if (!ReferenceEquals(first, warm))
            throw new InvalidOperationException("Overview history snapshot cache missed on unchanged file.");

        // Parameter changes must invalidate a derived view, while the original
        // 4/120 key must become stable again after returning to it.
        var different = await ReadOverviewSnapshotAsync(5, 120, token).ConfigureAwait(false);
        if (ReferenceEquals(different, first))
            throw new InvalidOperationException("Overview history cap invalidation failed.");
        var primed = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
        if (primed.Recent.Length != first.Recent.Length ||
            primed.ExpectedStates.Count != first.ExpectedStates.Count)
            throw new InvalidOperationException("Overview history cached content changed unexpectedly.");

        const int iterations = 120;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            var result = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
            if (!ReferenceEquals(result, primed))
                throw new InvalidOperationException("Overview unchanged-history cache identity regressed.");
        }
        double cacheMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long cacheBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // Vary only the max-recent capacity, forcing a safe rebuild from
        // exactly the same local history, never touching disk contents.
        before = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
            _ = await ReadOverviewSnapshotAsync(i % 2 == 0 ? 4 : 5, 120, token).ConfigureAwait(false);
        double rebuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long rebuildBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        _ = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            _ = await ReadOverviewSnapshotAsync(4, 120, cancelled.Token).ConfigureAwait(false);
            throw new InvalidOperationException("Overview cached read ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }

        return $"OVERVIEW_HISTORY_SNAPSHOT_CACHE_SMOKE_OK iterations={iterations} " +
            $"unchangedWallMs={cacheMs:F3} forcedRebuildWallMs={rebuildMs:F3} " +
            $"unchangedAllocatedB={cacheBytes} forcedRebuildAllocatedB={rebuildBytes} " +
            $"recent={primed.Recent.Length} expected={primed.ExpectedStates.Count} " +
            "maxRecentInvalidation=true cancellation=true";
    }

    private static TweakBatchRecord MarkBatchRestoreResults(
        TweakBatchRecord batch, IReadOnlyList<bool> verified)
    {
        if (verified.Count != batch.Items.Count)
            throw new ArgumentException(
                "Restore read-back count differs from batch item count.", nameof(verified));

        // Store each verified outcome independently. In a partially failed
        // batch Overview must use Previous only for successfully restored
        // items, and Applied for the remainder.
        var updated = new TweakBatchItem[verified.Count];
        bool completelyRestored = true;
        for (int index = 0; index < updated.Length; index++)
        {
            bool succeeded = verified[index];
            updated[index] = batch.Items[index] with { Restored = succeeded };
            if (!succeeded) completelyRestored = false;
        }
        if (RustNativeCore.TrySummarizeTweakBatchRestore(verified, out var summary))
            completelyRestored = summary.CompletelyRestored != 0;
        return batch with { Items = updated, Restored = completelyRestored };
    }

    internal static string RunPartialRestoreHistorySmoke()
    {
        var items = new[]
        {
            new TweakBatchItem("demo.a", "A", "system", Previous: true, Applied: false),
            new TweakBatchItem("demo.b", "B", "system", Previous: false, Applied: true),
            new TweakBatchItem("demo.c", "C", "system", Previous: true, Applied: false)
        };
        var batch = new TweakBatchRecord("fixture", DateTimeOffset.UtcNow, "regression", items);
        var partial = MarkBatchRestoreResults(batch, new[] { true, false, true });
        if (partial.Restored ||
            !partial.Items[0].Restored || partial.Items[1].Restored || !partial.Items[2].Restored)
            throw new InvalidOperationException(
                "Partial batch restore lost successful per-item read-back results.");

        // Expected-state projection is what Overview uses after restoration.
        bool[] expected = partial.Items.Select(item =>
            (partial.Restored || item.Restored) ? item.Previous : item.Applied).ToArray();
        if (!expected.SequenceEqual(new[] { true, true, true }))
            throw new InvalidOperationException("Overview projection ignored partially restored tweaks.");

        var complete = MarkBatchRestoreResults(partial, new[] { true, true, true });
        if (!complete.Restored || complete.Items.Any(x => !x.Restored))
            throw new InvalidOperationException("Complete batch restore did not mark every item.");

        var failed = MarkBatchRestoreResults(complete, new[] { false, false, false });
        if (failed.Restored || failed.Items.Any(x => x.Restored))
            throw new InvalidOperationException("Failed batch restore kept stale success flags.");

        bool invalidRejected = false;
        try { _ = MarkBatchRestoreResults(batch, new[] { true }); }
        catch (ArgumentException) { invalidRejected = true; }
        if (!invalidRejected)
            throw new InvalidOperationException("Restore outcomes did not match item count.");

        return "TWEAK_PARTIAL_RESTORE_HISTORY_SMOKE_OK success=2 failed=1 " +
               "perItem=true overviewProjection=true complete=true staleFlagsCleared=true " +
               "wrongCountRejected=true realTweaksApplied=0 realHistoryWrites=0";
    }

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

    private static readonly Lazy<Dictionary<string, TweakDefinition>> Resolver = new(BuildResolver, true);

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
