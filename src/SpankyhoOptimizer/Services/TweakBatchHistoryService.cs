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
        return await ReadOverviewSnapshotAsyncPhase(maxRecent, maxBatches, token);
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
        return await RunOverviewSnapshotCacheSmokeAsyncPhase(token, primed, iterations, before, started);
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
        return RunPartialRestoreHistorySmokePhase();
    }


    private static readonly Lazy<Dictionary<string, TweakDefinition>> Resolver = new(BuildResolver, true);


}
