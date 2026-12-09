using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{
    private static TaskInfo[] MergeCachedStates(IReadOnlyList<TaskInfo> source, IReadOnlyList<(string Path, bool Enabled)> changes)
    {
        var items = source.ToArray();
        if (changes.Count == 0) return items;

        // Ordinary single-task toggles should not allocate and hash a full
        // scheduler inventory dictionary. Preserve the original last-match
        // path behavior, including case-insensitive comparison and repeated
        // changes to the same scheduled task.
        if (changes.Count <= 4)
        {
            foreach (var change in changes)
                for (int i = items.Length - 1; i >= 0; i--)
                    if (string.Equals(items[i].Path, change.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        items[i] = items[i] with { Enabled = change.Enabled };
                        break;
                    }
            return items;
        }

        // Larger batches retain O(N+M) lookup, without a LINQ projection and
        // tuple allocation for each of the inventory rows.
        var index = new Dictionary<string, int>(items.Length, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Length; i++) index.Add(items[i].Path, i);
        foreach (var change in changes)
            if (index.TryGetValue(change.Path, out int i))
                items[i] = items[i] with { Enabled = change.Enabled };
        return items;
    }

    private static void UpdateCachedStates(IReadOnlyList<(string Path, bool Enabled)> changes)
    {
        TaskInfo[]? persisted = null;
        TaskInfo[]? basicPersisted = null;
        lock (CacheLock)
        {
            // Invalidate any in-flight scans so an older COM result cannot overwrite the
            // state we have just verified through SetEnabled/SetEnabledBatch.
            _cacheGeneration++;

            if (_cache != null)
            {
                persisted = MergeCachedStates(_cache, changes);
                _cache = persisted;
                _cacheAt = DateTime.UtcNow;
                _needsBackgroundRefresh = false;
            }

            if (_basicCache != null)
            {
                basicPersisted = MergeCachedStates(_basicCache, changes);
                _basicCache = basicPersisted;
                _basicCacheAt = DateTime.UtcNow;
                _basicNeedsBackgroundRefresh = false;
            }
            if (persisted != null)
                PersistentHardwareCacheService.WriteMachineStable(PersistentCacheKey, persisted);
            else
                PersistentHardwareCacheService.Remove(PersistentCacheKey);

            if (basicPersisted != null)
                PersistentHardwareCacheService.WriteMachineStable(BasicPersistentCacheKey, basicPersisted);
            else
                PersistentHardwareCacheService.Remove(BasicPersistentCacheKey);
        }
    }
    public static bool NeedsBackgroundRefresh
    {
        get { lock (CacheLock) return _needsBackgroundRefresh; }
    }

    public static bool NeedsBasicBackgroundRefresh
    {
        get { lock (CacheLock) return _basicNeedsBackgroundRefresh; }
    }

}
