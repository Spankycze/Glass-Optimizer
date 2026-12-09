using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{
    public static IReadOnlyList<TaskInfo>? TryGetFreshSnapshot()
    {
        lock (CacheLock)
            return _cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl ? _cache : null;
    }

    public static IReadOnlyList<TaskInfo>? TryGetBasicFreshSnapshot()
    {
        lock (CacheLock)
        {
            if (_basicCache != null && DateTime.UtcNow - _basicCacheAt < MemoryCacheTtl)
                return _basicCache;
            if (_cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                return _cache;
            return null;
        }
    }

    public static Task<bool> TryWarmBasicDisplaySnapshotAsync(CancellationToken token = default) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return TryGetBasicDisplaySnapshot() != null;
        }, token);

    public static Task<bool> TryWarmDisplaySnapshotAsync(CancellationToken token = default) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return TryGetDisplaySnapshot() != null;
        }, token);

    public static IReadOnlyList<TaskInfo>? TryGetBasicDisplaySnapshot()
    {
        var memory = TryGetBasicFreshSnapshot();
        if (memory != null) return memory;

        TaskInfo[]? persisted = null;
        if (!PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                BasicPersistentCacheKey, PersistentCacheTtl, out persisted) || persisted == null)
        {
            _ = PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                PersistentCacheKey, PersistentCacheTtl, out persisted);
        }
        if (persisted == null) return null;

        lock (CacheLock)
        {
            _basicCache = persisted;
            _basicCacheAt = DateTime.UtcNow;
            _basicNeedsBackgroundRefresh = true;
        }
        LogService.Info("tasks", $"Persistent basic task inventory display hit count={persisted.Length} refreshPending=true");
        return persisted;
    }

    public static IReadOnlyList<TaskInfo>? TryGetDisplaySnapshot()
    {
        var memory = TryGetFreshSnapshot();
        if (memory != null) return memory;

        if (!PersistentHardwareCacheService.TryReadMachineStable<TaskInfo[]>(
                PersistentCacheKey, PersistentCacheTtl, out var persisted) ||
            persisted == null)
            return null;

        lock (CacheLock)
        {
            _cache = persisted;
            _cacheAt = DateTime.UtcNow;
            _needsBackgroundRefresh = true;
        }
        LogService.Info("tasks", $"Persistent task inventory display hit count={persisted.Length} refreshPending=true");
        return persisted;
    }
    public async Task<IReadOnlyList<TaskInfo>> GetBasicAsync(bool forceRefresh = false, CancellationToken token = default)
    {
        DateTime requestStartedAt = DateTime.UtcNow;
        lock (CacheLock)
        {
            if (!forceRefresh && _basicCache != null && DateTime.UtcNow - _basicCacheAt < MemoryCacheTtl)
                return _basicCache;
            if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                return _cache;
        }

        await BasicLoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (CacheLock)
            {
                if (_basicCache != null && DateTime.UtcNow - _basicCacheAt < MemoryCacheTtl &&
                    (!forceRefresh || _basicCacheAt >= requestStartedAt))
                    return _basicCache;
                if (_cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                {
                    if (!forceRefresh) return _cache;
                    if (_cacheAt >= requestStartedAt)
                    {
                        _basicCache = _cache;
                        _basicCacheAt = _cacheAt;
                        _basicNeedsBackgroundRefresh = false;
                        return _cache;
                    }
                }
            }

            // Run persisted JSON reads after the first suspension and under the
            // basic single-flight gate. Eight UI callers must not each deserialize
            // the same file or block the WinUI dispatcher before their first await.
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
                                return _cache;
                            _basicCache = restored;
                            _basicCacheAt = DateTime.UtcNow;
                            _basicNeedsBackgroundRefresh = true;
                            LogService.Info("tasks", $"Persistent basic task inventory cache hit count={restored.Length} refreshPending=true via=async");
                            return restored;
                        }
                    }
                }
            }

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
        finally { BasicLoadGate.Release(); }
    }

    public async Task<IReadOnlyList<TaskInfo>> GetAsync(bool forceRefresh = false, CancellationToken token = default)
    {
        DateTime requestStartedAt = DateTime.UtcNow;
        lock (CacheLock)
        {
            if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < MemoryCacheTtl)
                return _cache;
        }
        await LoadGate.WaitAsync(token).ConfigureAwait(false);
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
