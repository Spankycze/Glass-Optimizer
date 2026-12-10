using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    public static IReadOnlyList<StartupEntry>? TryGetFreshSnapshot()
    {
        int generation;
        lock (CacheLock)
        {
            if (_cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(2))
                return _cache;
            generation = _cacheGeneration;
        }

        var persisted = TryReadPersistentSnapshot();
        if (persisted != null)
        {
            lock (CacheLock)
            {
                // Disk hydration may have overlapped a startup mutation.
                // Reject the old result, not just its cache publication.
                if (generation != _cacheGeneration)
                    return null;
                SeedPublisherCacheFromSnapshot(persisted);
                _cache = persisted;
                _cacheAt = DateTime.UtcNow;
                _displayCache = persisted;
                _displayCacheNeedsRefresh = true;
                _cacheNeedsBackgroundRefresh = true;
                _primaryPersistentSnapshotCache = persisted;
            }
            LogService.Info("startup", $"STARTUP_PERSISTENT_HIT count={persisted.Length}");
            return persisted;
        }

        return null;
    }

    public static IReadOnlyList<StartupEntry>? TryGetMemoryDisplaySnapshot()
    {
        lock (CacheLock)
        {
            if (_cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(2))
                return _cache;
            if (_displayCache != null)
            {
                _cacheNeedsBackgroundRefresh = _displayCacheNeedsRefresh;
                return _displayCache;
            }
        }
        return null;
    }

    public static IReadOnlyList<StartupEntry>? TryGetDisplaySnapshot()
    {
        var memory = TryGetMemoryDisplaySnapshot();
        if (memory != null)
            return memory;

        if (!UserScopedCacheService.TryRead<StartupEntry[]>(
                PersistentSnapshotKey, DisplaySnapshotTtl, out var persisted, out var age) ||
            persisted is not { Length: > 0 })
            return null;

        bool fresh = age <= PersistentSnapshotTtl;
        lock (CacheLock)
        {
            SeedPublisherCacheFromSnapshot(persisted);
            _displayCache = persisted;
            _displayCacheNeedsRefresh = true;
            _primaryPersistentSnapshotCache = persisted;
            if (fresh)
            {
                _cache = persisted;
                _cacheAt = DateTime.UtcNow;
            }
            _cacheNeedsBackgroundRefresh = true;
        }

        LogService.Info("startup", fresh
            ? $"STARTUP_PERSISTENT_HIT count={persisted.Length}"
            : $"STARTUP_STALE_DISPLAY_HIT count={persisted.Length} ageSec={age.TotalSeconds:0}");
        return persisted;
    }

    internal static void ClearMemoryCacheForSmoke()
    {
        lock (CacheLock)
        {
            _cache = null;
            _cacheAt = default;
            _displayCache = null;
            _displayCacheNeedsRefresh = false;
            _cacheNeedsBackgroundRefresh = false;
            _flight = null;
            _flightGeneration = -1;
            _primaryPersistentSnapshotCache = null;
            _deltaBaselineCache = null;
            _deltaBaselineLoaded = false;
            PublisherCache.Clear();
        }
    }

    private static void MarkDisplayCacheForRefreshLocked()
    {
        // Must run inside CacheLock. Retain stale UI rows and force hydration.
        _displayCacheNeedsRefresh = _displayCache != null;
        _cacheNeedsBackgroundRefresh = _displayCacheNeedsRefresh;
    }

    public static void InvalidateCache(bool invalidateTaskScheduler = false)
    {
        lock (CacheLock)
        {
            _cache = null;
            _cacheAt = default;
            // Retain the old display while a refresh runs, but ALWAYS
            // schedule new inventory hydration; previously manual Obnovit
            // left _displayCache with refreshPending=false forever.
            MarkDisplayCacheForRefreshLocked();
            _cacheGeneration++;
            // Same lock as fresh disk publication. Do not remove the file
            // outside the critical section and let a stale writer restore it.
            UserScopedCacheService.Remove(PersistentSnapshotKey);
        }
        if (invalidateTaskScheduler)
            TaskSchedulerService.InvalidateCache();
    }

    private static StartupEntry[]? TryReadPersistentSnapshot()
    {
        if (!UserScopedCacheService.TryRead<StartupEntry[]>(PersistentSnapshotKey, PersistentSnapshotTtl, out var value) || value is null)
            return null;
        // Older inventories included Explorer metadata as toggleable entries.
        // Reload rather than showing those entries until the cache expires.
        return value.Any(item =>
            RustNativeCore.TryIsLegacyStartupDesktopIni(item.SourceKind, item.SourceId, out bool isLegacy)
                ? isLegacy
                : string.Equals(item.SourceKind, "StartupFolder", StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(Path.GetFileName(item.SourceId), "desktop.ini", StringComparison.OrdinalIgnoreCase))
            ? null : value;
    }

    private static void SeedPublisherCacheFromSnapshot(IEnumerable<StartupEntry> items)
    {
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.FilePath) ||
                string.IsNullOrWhiteSpace(item.Publisher))
                continue;
            PublisherCache[item.FilePath] = item.Publisher;
        }
    }

    private static StartupEntry[]? EnsureDeltaBaselineLoaded()
    {
        lock (CacheLock)
            if (_deltaBaselineLoaded)
                return _deltaBaselineCache;

        StartupEntry[]? loaded = null;
        if (UserScopedCacheService.TryRead<StartupEntry[]>(
                DeltaBaselineKey, TimeSpan.FromDays(30), out var previous, out _) &&
            previous is { Length: > 0 })
            loaded = previous;

        lock (CacheLock)
        {
            if (!_deltaBaselineLoaded)
            {
                _deltaBaselineCache = loaded;
                _deltaBaselineLoaded = true;
            }
            return _deltaBaselineCache;
        }
    }

    private static bool ShouldPersistDeltaBaseline(
        IReadOnlyList<StartupEntry>? committed,
        IReadOnlyList<StartupEntry> current,
        DateTime committedUtc, DateTime nowUtc)
    {
        bool committedPresent = committed is not null;
        int committedCount = committed?.Count ?? 0;
        bool seqEqual = committedPresent && committedCount == current.Count && committed!.SequenceEqual(current);
        if (RustNativeCore.TryShouldPersistStartupDeltaBaseline(
                committedPresent, committedCount, current.Count, committedUtc, nowUtc, seqEqual, out bool shouldPersist))
            return shouldPersist;

        return !committedPresent ||
            committedCount != current.Count ||
            committedUtc == default ||
            nowUtc <= committedUtc ||
            nowUtc - committedUtc >= DeltaBaselineRefreshInterval ||
            !seqEqual;
    }

    private static StartupInventoryDelta ComputeDelta(IReadOnlyList<StartupEntry> current)
    {
        var previous = EnsureDeltaBaselineLoaded();
        return previous is { Length: > 0 }
            ? ComputeDeltaFrom(previous, current)
            : new StartupInventoryDelta(0, 0, 0);
    }

    private static StartupInventoryDelta ComputeDeltaFrom(
        IReadOnlyList<StartupEntry> previous,
        IReadOnlyList<StartupEntry> current)
    {
        if (RustNativeCore.TryComputeStartupDelta(previous, current, out var nativeDelta))
            return nativeDelta;

        // A single old-ID dictionary and a current-ID set replace two
        // ToDictionary allocations and three LINQ sweeps. Remove matched
        // old entries so dictionary.Count is exactly the removed count.
        // Duplicate legacy snapshot IDs are ignored rather than throwing.
        var oldMap = new Dictionary<string, StartupEntry>(
            previous.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var item in previous)
            oldMap.TryAdd(item.Id, item);
        var currentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int added = 0, changed = 0;
        foreach (var item in current)
        {
            if (!currentIds.Add(item.Id)) continue;
            if (!oldMap.Remove(item.Id, out var old))
            {
                added++;
                continue;
            }
            if (!string.Equals(old.Command, item.Command, StringComparison.Ordinal) ||
                old.Enabled != item.Enabled ||
                !string.Equals(old.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase))
                changed++;
        }
        return new StartupInventoryDelta(added, oldMap.Count, changed);
    }
}
