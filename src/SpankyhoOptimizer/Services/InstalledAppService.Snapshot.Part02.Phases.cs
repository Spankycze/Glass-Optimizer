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

    public static Task<IReadOnlyList<InstalledAppInfo>> GetInstalledAsyncPhase(CancellationToken token, bool forceRefresh, bool includeLogos)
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
}
