using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{
    internal static int ScanCountForDiagnostics => Volatile.Read(ref _scanCount);
    internal static int BasicScanCountForDiagnostics => Volatile.Read(ref _basicScanCount);

    internal static void ClearMemoryCacheForSmoke()
    {
        lock (CacheLock)
        {
            _cache = null;
            _cacheAt = default;
            _needsBackgroundRefresh = false;
        }
    }

    internal static void RunCacheMergeSmoke()
    {
        TaskInfo[] source =
        {
            new(@"\Smoke\A", "A", true),
            new(@"\Smoke\B", "B", false)
        };
        var merged = MergeCachedStates(source, new[] { (@"\Smoke\A", false), (@"\Smoke\B", true) });
        if (merged.Length != 2 || merged[0].Enabled || !merged[1].Enabled || !source[0].Enabled || source[1].Enabled)
            throw new InvalidOperationException("Task Scheduler cache merge smoke failed.");
        var unchanged = MergeCachedStates(source, Array.Empty<(string Path, bool Enabled)>());
        var repeated = MergeCachedStates(source, new[]
        {
            (@"\smoke\a", false), (@"\Smoke\A", true),
            (@"\Smoke\A", false), (@"\SMOKE\B", true)
        });
        var batch = MergeCachedStates(source, new[]
        {
            (@"\smoke\a", false), (@"\Smoke\B", true),
            (@"\Missing", true), (@"\Smoke\A", true), (@"\SMOKE\A", false)
        });
        if (ReferenceEquals(unchanged, source) || unchanged.Length != 2 ||
            !unchanged[0].Enabled || unchanged[1].Enabled ||
            repeated[0].Enabled || !repeated[1].Enabled ||
            batch[0].Enabled || !batch[1].Enabled ||
            !source[0].Enabled || source[1].Enabled)
            throw new InvalidOperationException("Task Scheduler empty/small/large merge parity failed.");
        LogService.Info("TASK_CACHE_MERGE_SMOKE_OK");
    }

    internal static async Task RunBasicCachePreservationSmokeAsync(CancellationToken token = default)
    {
        InvalidateCache();
        var service = new TaskSchedulerService();

        // Force both read-only COM consumers to start against an invalidated
        // cache. The basic request must join the in-flight full scan rather
        // than issuing a duplicate 256-task COM enumeration.
        int basicBeforeJoin = BasicScanCountForDiagnostics;
        Task<IReadOnlyList<TaskInfo>> fullScan =
            service.GetAsync(forceRefresh: true, token);
        Task<IReadOnlyList<TaskInfo>> basicJoin =
            service.GetBasicAsync(forceRefresh: true, token);
        var fullResult = await fullScan.ConfigureAwait(false);
        var basicResult = await basicJoin.ConfigureAwait(false);
        if (fullResult.Count == 0 || basicResult.Count != fullResult.Count ||
            BasicScanCountForDiagnostics != basicBeforeJoin)
            throw new InvalidOperationException(
                $"Task basic/full scan coalescing failed: full={fullResult.Count} basic={basicResult.Count} duplicateScans={BasicScanCountForDiagnostics - basicBeforeJoin}.");
        LogService.Info("TASK_BASIC_FULL_COALESCE_SMOKE_OK tasks=" +
            basicResult.Count + " extraBasicScans=0");

        InvalidateCache();
        var fullOnly = await service.GetAsync(forceRefresh: true, token).ConfigureAwait(false);
        int basicScansAfterFull = BasicScanCountForDiagnostics;
        var basicFromFull = await service.GetBasicAsync(forceRefresh: false, token)
            .ConfigureAwait(false);
        if (!ReferenceEquals(fullOnly, basicFromFull) ||
            BasicScanCountForDiagnostics != basicScansAfterFull)
            throw new InvalidOperationException(
                "Full task inventory did not publish its basic view for cache reuse.");
        LogService.Info("TASK_BASIC_FULL_PUBLISH_SMOKE_OK tasks=" +
            basicFromFull.Count + " extraBasicScans=0");

        // Cold cache hydration has to be nonblocking for its caller and single-flight.
        // The full scan above has written the enriched persistent TaskInfo[].
        ClearMemoryCacheForSmoke();
        int fullScansBefore = ScanCountForDiagnostics;
        var callSw = System.Diagnostics.Stopwatch.StartNew();
        var concurrent = new Task<IReadOnlyList<TaskInfo>>[8];
        for (int i = 0; i < concurrent.Length; i++)
            concurrent[i] = service.GetAsync(forceRefresh: false, token);
        callSw.Stop();
        var loaded = await Task.WhenAll(concurrent).ConfigureAwait(false);
        if (callSw.ElapsedMilliseconds > 100 ||
            loaded.Any(x => !ReferenceEquals(x, loaded[0])) ||
            ScanCountForDiagnostics != fullScansBefore ||
            loaded[0].Count != fullOnly.Count)
            throw new InvalidOperationException(
                $"Task persistent async sharing failed: callerMs={callSw.ElapsedMilliseconds} scans={ScanCountForDiagnostics - fullScansBefore}.");
        LogService.Info("TASK_ASYNC_PERSISTENT_SMOKE_OK readers=8 callerMs=" +
            callSw.ElapsedMilliseconds + " extraComScans=0");

        InvalidateCache();
        var fresh = await service.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
        if (fresh.Count == 0)
            throw new InvalidOperationException("Task Scheduler basic cache preservation smoke has empty inventory.");

        lock (CacheLock)
        {
            _basicCache = null;
            _basicCacheAt = default;
        }
        int persistedBasicBefore = BasicScanCountForDiagnostics;
        var basicCallSw = System.Diagnostics.Stopwatch.StartNew();
        var parallelBasic = new Task<IReadOnlyList<TaskInfo>>[8];
        for (int i = 0; i < parallelBasic.Length; i++)
            parallelBasic[i] = service.GetBasicAsync(forceRefresh: false, token);
        basicCallSw.Stop();
        var basicReads = await Task.WhenAll(parallelBasic).ConfigureAwait(false);
        if (basicCallSw.ElapsedMilliseconds > 100 ||
            basicReads.Any(x => !ReferenceEquals(x, basicReads[0])) ||
            BasicScanCountForDiagnostics != persistedBasicBefore)
            throw new InvalidOperationException(
                $"Task basic persistent sharing failed: callerMs={basicCallSw.ElapsedMilliseconds} scans={BasicScanCountForDiagnostics - persistedBasicBefore}.");
        LogService.Info("TASK_BASIC_ASYNC_PERSISTENT_SMOKE_OK readers=8 callerMs=" +
            basicCallSw.ElapsedMilliseconds + " extraComScans=0");

        int scansBefore = BasicScanCountForDiagnostics;
        UpdateCachedStates(Array.Empty<(string Path, bool Enabled)>());
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var cached = await service.GetBasicAsync(forceRefresh: false, token).ConfigureAwait(false);
        sw.Stop();

        int extraScans = BasicScanCountForDiagnostics - scansBefore;
        if (extraScans != 0)
            throw new InvalidOperationException($"Task Scheduler basic cache was discarded after verified state update: extraScans={extraScans}.");
        if (cached.Count != fresh.Count)
            throw new InvalidOperationException($"Task Scheduler basic cache count changed after state update: fresh={fresh.Count} cached={cached.Count}.");
        if (sw.ElapsedMilliseconds > 25)
            throw new InvalidOperationException($"Task Scheduler basic cache post-update read is too slow: {sw.ElapsedMilliseconds} ms.");

        LogService.Info("TASK_BASIC_CACHE_PRESERVATION_SMOKE_OK " +
            $"tasks={cached.Count} cachedMs={sw.ElapsedMilliseconds} extraScans={extraScans}");
    }

}
