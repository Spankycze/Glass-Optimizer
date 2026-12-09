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

    public static Task<IReadOnlyList<InstalledAppInfo>> GetInstalledAsync(CancellationToken token = default, bool forceRefresh = false, bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (!forceRefresh && cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return Task.FromResult(cache);
            if (!forceRefresh && !includeLogos && _detailFlight != null && !_detailFlight.IsCompleted)
            {
                Interlocked.Increment(ref _summaryJoinDetailCount);
                LogService.Info("debloat", "INSTALLED_APP_SUMMARY_JOIN_DETAIL source=initial-cache-check");
                return AwaitDetailFlightAsSummaryAsync(_detailFlight, token);
            }

            var flight = includeLogos ? _detailFlight : _summaryFlight;
            if (flight != null && !flight.IsCompleted)
                return flight.WaitAsync(token);
        }

        if (!forceRefresh && !includeLogos &&
            UserScopedCacheService.TryRead<InstalledAppInfo[]>(PersistentSummaryKey, PersistentSummaryTtl, out var persisted) &&
            persisted is { Length: > 0 })
        {
            lock (CacheLock)
            {
                if (_summaryCache == null || DateTime.UtcNow - _summaryCacheAt >= TimeSpan.FromMinutes(5))
                {
                    _summaryCache = persisted;
                    _summaryCacheAt = DateTime.UtcNow;
                    _summaryNeedsBackgroundRefresh = false;
                }
                LogService.Info("debloat", $"Persistent installed-app summary cache hit count={_summaryCache.Length} refreshPending={_summaryNeedsBackgroundRefresh}");
                return Task.FromResult<IReadOnlyList<InstalledAppInfo>>(_summaryCache);
            }
        }

        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (!forceRefresh && cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return Task.FromResult(cache);
            if (!forceRefresh && !includeLogos && _detailFlight != null && !_detailFlight.IsCompleted)
            {
                Interlocked.Increment(ref _summaryJoinDetailCount);
                LogService.Info("debloat", "INSTALLED_APP_SUMMARY_JOIN_DETAIL source=create-flight-check");
                return AwaitDetailFlightAsSummaryAsync(_detailFlight, token);
            }
            var flight = includeLogos ? _detailFlight : _summaryFlight;
            if (flight != null && !flight.IsCompleted)
                return flight.WaitAsync(token);

            if (forceRefresh) _inventoryGeneration++;
            int generation = _inventoryGeneration;
            // The detail scan stays in this process: a worker inherits our token, so a
            // child would add a process launch without adding any privilege.
            var created = !includeLogos
                ? Task.Run(() => Scan(CancellationToken.None, includeLogos, generation))
                : RefreshDetailFromFreshSummaryAsync(generation, CancellationToken.None);
            if (includeLogos) _detailFlight = created; else _summaryFlight = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                lock (CacheLock)
                {
                    if (includeLogos)
                    {
                        if (ReferenceEquals(_detailFlight, created)) _detailFlight = null;
                    }
                    else if (ReferenceEquals(_summaryFlight, created))
                    {
                        _summaryFlight = null;
                    }
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return created.WaitAsync(token);
        }
    }

    private static async Task<IReadOnlyList<InstalledAppInfo>> RefreshDetailFromFreshSummaryAsync(
        int generation,
        CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var summary = await Task.Run(
            () => Scan(token, includeLogos: false, generation),
            token).ConfigureAwait(false);
        long summaryMs = sw.ElapsedMilliseconds;

        if (!UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                PersistentLogoMapKey, PersistentLogoMapTtl, out var persistedLogos) ||
            persistedLogos == null || persistedLogos.Count == 0)
        {
            LogService.Info("debloat", $"DEBLOAT_DETAIL_FAST_FALLBACK reason=no-logo-map summaryMs={summaryMs}");
            return await Task.Run(() => Scan(token, includeLogos: true, generation), token).ConfigureAwait(false);
        }

        var detailed = new InstalledAppInfo[summary.Count];
        int resolved = 0;
        List<int>? missing = null;
        for (int i = 0; i < summary.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var app = summary[i];
            if (!persistedLogos.TryGetValue(app.PackageFullName, out var logo) ||
                (logo != null && !File.Exists(logo)))
            {
                missing ??= new List<int>();
                missing.Add(i);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(logo)) resolved++;
            LogoPathCache.Set(app.PackageFullName, logo);
            detailed[i] = app with { LogoPath = logo };
        }

        const int MaxIncrementalMissingLogos = 8;
        if (missing is { Count: > MaxIncrementalMissingLogos })
        {
            LogService.Info("debloat", $"DEBLOAT_DETAIL_FAST_FALLBACK reason=coverage missing={missing.Count} summaryMs={summaryMs}");
            return await Task.Run(() => Scan(token, includeLogos: true, generation), token).ConfigureAwait(false);
        }

        if (missing is { Count: > 0 })
        {
            var updatedLogos = new Dictionary<string, string?>(persistedLogos, StringComparer.OrdinalIgnoreCase);
            foreach (int i in missing)
            {
                token.ThrowIfCancellationRequested();
                var app = summary[i];
                var pkg = FindRegisteredPackage(app.PackageFullName, allUsers: false, includeDetails: true);
                string? logo = null;
                if (pkg is { } found)
                {
                    if (found.InstalledRoot is not null &&
                        TryRebasePersistedLogo(app.PackageName, app.PackageFullName, found.InstalledRoot, updatedLogos, out var rebased))
                    {
                        logo = rebased;
                    }
                    else
                    {
                        logo = ResolveLogo(found.InstalledRoot, found.LogoRelativePath);
                    }
                }
                if (!string.IsNullOrWhiteSpace(logo)) resolved++;
                LogoPathCache.Set(app.PackageFullName, logo);
                updatedLogos[app.PackageFullName] = logo;
                detailed[i] = app with { LogoPath = logo };
            }
            lock (PersistentLogoMapLock)
                _persistentLogoMapMemory = new Dictionary<string, string?>(updatedLogos, StringComparer.OrdinalIgnoreCase);
            UserScopedCacheService.Write(PersistentLogoMapKey, updatedLogos);
        }

        PublishCache(detailed, includeLogos: true, generation);
        LogService.Info("debloat",
            $"DEBLOAT_DETAIL_FAST_REFRESH count={detailed.Length} logos={resolved} incremental={missing?.Count ?? 0} summaryMs={summaryMs} totalMs={sw.ElapsedMilliseconds}");
        return detailed;
    }

    private static async Task<IReadOnlyList<InstalledAppInfo>> AwaitDetailFlightAsSummaryAsync(
        Task<IReadOnlyList<InstalledAppInfo>> detailFlight,
        CancellationToken token)
    {
        await detailFlight.WaitAsync(token).ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_summaryCache != null && DateTime.UtcNow - _summaryCacheAt < TimeSpan.FromMinutes(5))
                return _summaryCache;
        }

        var detail = await detailFlight.ConfigureAwait(false);
        return detail.Select(x => string.IsNullOrWhiteSpace(x.LogoPath) ? x : x with { LogoPath = null }).ToArray();
    }

    private static void PublishCache(IReadOnlyList<InstalledAppInfo> result, bool includeLogos, int generation)
    {
        InstalledAppInfo[] summary = includeLogos
            ? result.Select(x => string.IsNullOrWhiteSpace(x.LogoPath) ? x : x with { LogoPath = null }).ToArray()
            : result as InstalledAppInfo[] ?? result.ToArray();
        DateTime now = DateTime.UtcNow;
        lock (CacheLock)
        {
            if (generation != _inventoryGeneration) return;
            _summaryCache = summary;
            _summaryCacheAt = now;
            _summaryNeedsBackgroundRefresh = false;
            if (includeLogos)
            {
                _detailCache = result;
                _detailCacheAt = now;
            }
            // The durable copy has to follow the same generation check as the
            // in-memory one. Written after the lock, an old inventory flight
            // could land last and leave the next start reading stale apps.
            UserScopedCacheService.Write(PersistentSummaryKey, summary);
        }
    }

    public static bool SummaryNeedsBackgroundRefresh
    {
        get { lock (CacheLock) return _summaryNeedsBackgroundRefresh; }
    }

    public static void TrimHeavyCache()
    {
        lock (CacheLock)
        {
            _inventoryGeneration++;
            _detailCache = null; _detailCacheAt = default;
            _detailFlight = null;
            LogoPathCache.Clear();
        }
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _inventoryGeneration++;
            _summaryCache = null; _detailCache = null;
            _summaryCacheAt = default; _detailCacheAt = default;
            _summaryFlight = null; _detailFlight = null;
            _summaryNeedsBackgroundRefresh = false;
            LogoPathCache.Clear();
        }
        UserScopedCacheService.Remove(PersistentSummaryKey);
    }

    internal static void ClearMemoryCacheForSmoke()
    {
        lock (CacheLock)
        {
            _summaryCache = null;
            _detailCache = null;
            _summaryCacheAt = default;
            _detailCacheAt = default;
            _summaryFlight = null;
            _detailFlight = null;
            _summaryNeedsBackgroundRefresh = false;
            LogoPathCache.Clear();
        }
        lock (PersistentLogoMapLock) _persistentLogoMapMemory = null;
    }

    public static (int Summary, int Detail, int Logos) CacheStats()
    {
        lock (CacheLock) return (_summaryCache?.Length ?? 0, _detailCache?.Count ?? 0, LogoPathCache.Count);
    }
}
