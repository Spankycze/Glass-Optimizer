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

public static partial class TweakBatchHistoryService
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


    private static readonly Lazy<Dictionary<string, TweakDefinition>> Resolver = new(BuildResolver, true);


}
