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

        return GetInstalledAsyncPhase(token, forceRefresh, includeLogos);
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

        return await RefreshDetailFromFreshSummaryTailPhaseAsync(token, generation, summary, persistedLogos, detailed, resolved, missing, summaryMs, sw);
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
