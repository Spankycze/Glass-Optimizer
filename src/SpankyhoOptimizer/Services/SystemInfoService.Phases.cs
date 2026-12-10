using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInfoService
{

    public static Task<OverviewSnapshot> GetSnapshotAsyncPhase(bool forceRefresh)
    {
        lock (CacheLock)
        {
            if (!forceRefresh && _cached != null && IsSnapshotFresh(_cachedAt, DateTime.UtcNow, SnapshotTtl))
            {
                if (_published != null) return _published.Task;
                // Only reachable for an older, still-valid locked snapshot.
                var published = new PublishedOverview(Task.FromResult(_cached), _cachedAt);
                System.Threading.Volatile.Write(ref _published, published);
                return published.Task;
            }
            if (!forceRefresh && _flight != null)
                return _flight;
            if (forceRefresh)
            {
                // Refresh only dynamic Overview data. CPU/baseboard/RAM identity is machine-stable
                // and is invalidated explicitly by HardwareSnapshotService.Invalidate() on hardware changes.
                // Clearing it here made every ordinary force refresh pay persistent JSON/WMI identity cost.
                _generation++;
                _cached = null;
                System.Threading.Volatile.Write(ref _published, null);
                _cachedAt = default;
            }

            int generation = _generation;
            var created = Task.Run(() =>
            {
                var snapshot = BuildSnapshot();
                lock (CacheLock)
                {
                    if (generation == _generation)
                    {
                        _cached = snapshot;
                        _cachedAt = DateTime.UtcNow;
                        var published = new PublishedOverview(Task.FromResult(snapshot), _cachedAt);
                        System.Threading.Volatile.Write(ref _published, published);
                    }
                }
                return snapshot;
            });
            _flight = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                lock (CacheLock)
                    if (ReferenceEquals(_flight, created)) _flight = null;
            }, System.Threading.CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return created;
        }
    }
}
