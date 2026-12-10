using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class InstalledAppService
{
    public static IReadOnlyList<InstalledAppInfo>? TryGetMemorySnapshot(bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            return cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5) ? cache : null;
        }
    }

    public static Task<bool> TryWarmDisplaySnapshotAsync(CancellationToken token = default) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return TryGetDisplaySnapshot() != null;
        }, token);

    public static IReadOnlyList<InstalledAppInfo>? TryGetDisplaySnapshot()
    {
        var memory = TryGetMemorySnapshot(includeLogos: false);
        if (memory != null) return memory;

        // The UI uses TryGetMemorySnapshot for first paint. Merely returning
        // the disk snapshot left that UI snapshot null, producing another
        // loading hero and a redundant page build after every cold hydration.
        int generation;
        lock (CacheLock) generation = _inventoryGeneration;
        if (!UserScopedCacheService.TryRead<InstalledAppInfo[]>(
                PersistentSummaryKey, DisplaySummaryTtl, out var persisted, out var age) ||
            persisted is not { Length: > 0 })
            return null;

        bool stale = age > PersistentSummaryTtl;
        lock (CacheLock)
        {
            // A refresh/explicit uninstall may have invalidated cache while
            // the disk read was running. Never resurrect an obsolete snapshot.
            if (generation != _inventoryGeneration) return null;
            if (_summaryCache != null &&
                DateTime.UtcNow - _summaryCacheAt < TimeSpan.FromMinutes(5))
                return _summaryCache;
            _summaryCache = persisted;
            _summaryCacheAt = DateTime.UtcNow;
            _summaryNeedsBackgroundRefresh = stale;
        }
        LogService.Info("debloat", stale
            ? $"DEBLOAT_STALE_DISPLAY_HIT count={persisted.Length} ageSec={age.TotalSeconds:0} hydrated=true"
            : $"DEBLOAT_PERSISTENT_DISPLAY_HIT count={persisted.Length} ageSec={age.TotalSeconds:0} hydrated=true");
        return persisted;
    }

    public static IReadOnlyList<InstalledAppInfo>? TryGetFreshSnapshot(bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return cache;
        }

        if (includeLogos)
        {
            var summary = TryGetFreshSnapshot(includeLogos: false);
            if (summary == null ||
                !UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                    PersistentLogoMapKey, PersistentLogoMapTtl, out var persistedLogos) ||
                persistedLogos == null ||
                persistedLogos.Count == 0)
                return null;

            int covered = 0;
            int resolved = 0;
            var detailed = summary.Select(app =>
            {
                if (!persistedLogos.TryGetValue(app.PackageFullName, out var logo))
                    return app;

                covered++;
                if (logo != null && !File.Exists(logo))
                    return app;

                if (!string.IsNullOrWhiteSpace(logo)) resolved++;
                LogoPathCache.Set(app.PackageFullName, logo);
                return app with { LogoPath = logo };
            }).ToArray();

            if (covered == 0) return null;

            lock (CacheLock)
            {
                _detailCache = detailed;
                _detailCacheAt = DateTime.UtcNow;
            }
            LogService.Info("debloat",
                $"Persistent installed-app detail cache hydrated count={detailed.Length} coverage={covered} logos={resolved}");
            return detailed;
        }

        if (!UserScopedCacheService.TryRead<InstalledAppInfo[]>(PersistentSummaryKey, PersistentSummaryTtl, out var persisted) ||
            persisted is not { Length: > 0 })
            return null;

        lock (CacheLock)
        {
            if (_summaryCache == null || DateTime.UtcNow - _summaryCacheAt >= TimeSpan.FromMinutes(5))
            {
                _summaryCache = persisted;
                _summaryCacheAt = DateTime.UtcNow;
                _summaryNeedsBackgroundRefresh = false;
                LogService.Info("debloat", $"Persistent installed-app summary cache hydrated count={persisted.Length} refreshPending=false");
            }
            return _summaryCache;
        }
    }


    public static bool SummaryNeedsBackgroundRefresh
    {
        get { lock (CacheLock) return _summaryNeedsBackgroundRefresh; }
    }


}
