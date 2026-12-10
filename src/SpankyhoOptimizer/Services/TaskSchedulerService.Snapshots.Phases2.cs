using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed partial class TaskSchedulerService
{

    public async Task<IReadOnlyList<TaskInfo>> GetAsyncPhase(bool forceRefresh, CancellationToken token, DateTime requestStartedAt)
    {
        try
        {
            lock (CacheLock)
            {
                if (_cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl &&
                    (!forceRefresh || _cacheAt >= requestStartedAt))
                    return _cache;
            }
            int generation;
            lock (CacheLock) generation = _cacheGeneration;
            if (!forceRefresh)
            {
                TaskInfo[]? restored = await Task.Run(() =>
                    PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                        PersistentCacheKey, PersistentCacheTtl, out var value) ? value : null, token)
                    .ConfigureAwait(false);
                if (restored != null)
                {
                    lock (CacheLock)
                    {
                        if (generation == _cacheGeneration)
                        {
                            _cache = restored;
                            _cacheAt = DateTime.UtcNow;
                            _needsBackgroundRefresh = true;
                            _basicCache = restored;
                            _basicCacheAt = _cacheAt;
                            _basicNeedsBackgroundRefresh = true;
                            LogService.Info("tasks", $"Persistent task inventory cache hit count={restored.Length} refreshPending=true via=async");
                            return restored;
                        }
                    }
                }
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Interlocked.Increment(ref _scanCount);
            IReadOnlyList<TaskInfo> parsed = await Task.Run(() => TaskSchedulerComService.GetAll(token), token).ConfigureAwait(false);
            sw.Stop();
            LogService.Info("tasks", $"COM inventory count={parsed.Count} ms={sw.Elapsed.TotalMilliseconds:0.0}");
            bool publish;
            lock (CacheLock)
            {
                publish = generation == _cacheGeneration;
                if (publish)
                {
                    _cache = parsed;
                    _cacheAt = DateTime.UtcNow;
                    _needsBackgroundRefresh = false;
                    // The enriched inventory is also a complete basic view.
                    // Reuse the same immutable snapshot; do not queue another
                    // basic COM walk just because that page loads next.
                    _basicCache = parsed;
                    _basicCacheAt = _cacheAt;
                    _basicNeedsBackgroundRefresh = false;
                    PersistentHardwareCacheService.WriteMachineStable(PersistentCacheKey,
                        parsed as TaskInfo[] ?? parsed.ToArray());
                }
            }
            if (!publish)
                LogService.Info("tasks", $"TASK_STALE_RESULT_DROPPED generation={generation} current={_cacheGeneration}");
            return parsed;
        }
        finally { LoadGate.Release(); }
    }
}
