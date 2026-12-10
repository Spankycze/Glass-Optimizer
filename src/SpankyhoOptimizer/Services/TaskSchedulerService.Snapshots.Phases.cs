using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{

    private (bool Handled, IReadOnlyList<TaskInfo> Result) GetBasicCacheCheckPhase(bool forceRefresh, DateTime requestStartedAt)
    {
            lock (CacheLock)
            {
                if (_basicCache != null && DateTime.UtcNow - _basicCacheAt < MemoryCacheTtl &&
                    (!forceRefresh || _basicCacheAt >= requestStartedAt))
                return (true, _basicCache);
                if (_cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                {
                if (!forceRefresh) return (true, _cache);
                    if (_cacheAt >= requestStartedAt)
                    {
                        _basicCache = _cache;
                        _basicCacheAt = _cacheAt;
                        _basicNeedsBackgroundRefresh = false;
                return (true, _cache);
                    }
                }
            }
        return (false, null!);
    }

    private async Task<(bool Handled, IReadOnlyList<TaskInfo> Result)> GetBasicRestorePhaseAsync(bool forceRefresh, CancellationToken token)
    {
            int restoreGeneration;
            lock (CacheLock) restoreGeneration = _cacheGeneration;
            if (!forceRefresh)
            {
                TaskInfo[]? restored = await Task.Run(() =>
                {
                    if (PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                            BasicPersistentCacheKey, PersistentCacheTtl, out var basic))
                        return basic;
                    return PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                        PersistentCacheKey, PersistentCacheTtl, out var full) ? full : null;
                }, token).ConfigureAwait(false);
                if (restored != null)
                {
                    lock (CacheLock)
                    {
                        if (restoreGeneration == _cacheGeneration)
                        {
                            if (_cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                    return (true, _cache);
                            _basicCache = restored;
                            _basicCacheAt = DateTime.UtcNow;
                            _basicNeedsBackgroundRefresh = true;
                            LogService.Info("tasks", $"Persistent basic task inventory cache hit count={restored.Length} refreshPending=true via=async");
                return (true, restored);
                        }
                    }
                }
            }
        return (false, null!);
    }

    private async Task<IReadOnlyList<TaskInfo>> GetBasicScanPhaseAsync(bool forceRefresh, CancellationToken token, DateTime requestStartedAt)
    {
            // A full inventory scan includes all basic task fields. If a full
            // COM walk is already running, wait for it instead of launching
            // a second 256-task COM walk in parallel. Forced refresh remains
            // correct: only accept a full result published after this request.
            if (LoadGate.CurrentCount == 0)
            {
                await LoadGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    lock (CacheLock)
                    {
                        if (_cache != null &&
                            DateTime.UtcNow - _cacheAt < MemoryCacheTtl &&
                            _cacheAt >= requestStartedAt)
                        {
                            _basicCache = _cache;
                            _basicCacheAt = _cacheAt;
                            _basicNeedsBackgroundRefresh = false;
                            return _cache;
                        }
                    }
                }
                finally { LoadGate.Release(); }
            }

            int generation;
            lock (CacheLock) generation = _cacheGeneration;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Interlocked.Increment(ref _basicScanCount);
            IReadOnlyList<TaskInfo> parsed = await Task.Run(
                () => TaskSchedulerComService.GetAll(token, includeStartupTrigger: false),
                token).ConfigureAwait(false);
            sw.Stop();
            LogService.Info("tasks", $"COM basic inventory count={parsed.Count} ms={sw.Elapsed.TotalMilliseconds:0.0}");
            bool publish;
            lock (CacheLock)
            {
                publish = generation == _cacheGeneration;
                if (publish)
                {
                    // A full scan may have completed after this slower basic
                    // scan began. Never overwrite that newer complete view.
                    if (_basicCache != null && _basicCacheAt >= requestStartedAt)
                        return _basicCache;
                    _basicCache = parsed;
                    _basicCacheAt = DateTime.UtcNow;
                    _basicNeedsBackgroundRefresh = false;
                    PersistentHardwareCacheService.WriteMachineStable(BasicPersistentCacheKey,
                        parsed as TaskInfo[] ?? parsed.ToArray());
                }
            }
            if (!publish)
                LogService.Info("tasks", $"TASK_BASIC_STALE_RESULT_DROPPED generation={generation} current={_cacheGeneration}");
            return parsed;
    }
}

