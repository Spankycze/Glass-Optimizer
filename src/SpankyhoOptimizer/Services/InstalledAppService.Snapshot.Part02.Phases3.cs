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

    public static Task<IReadOnlyList<InstalledAppInfo>> GetInstalledAsyncPhase2(CancellationToken token, bool forceRefresh, bool includeLogos)
    {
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
}
