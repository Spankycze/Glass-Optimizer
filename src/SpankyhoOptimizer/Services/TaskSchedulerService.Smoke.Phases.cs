using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{

    private static async Task<(TaskSchedulerService Service, IReadOnlyList<TaskInfo> FullOnly)> RunBasicCacheCoalescePhaseAsync(CancellationToken token)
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
        return (service, fullOnly);
    }

    private static async Task<IReadOnlyList<TaskInfo>> RunBasicCacheConcurrentPhaseAsync(TaskSchedulerService service, CancellationToken token, IReadOnlyList<TaskInfo> fullOnly)
    {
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
        return fresh;
    }
}

