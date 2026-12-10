using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NetworkTransitionStateService
{

    private static async Task<NetworkTransitionState> LoadOrRestoreAsyncPhase()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int generation;
            lock (Gate)
            {
                if (IsCacheFresh(DateTime.UtcNow))
                    return _cache!;
                generation = _generation;
            }

            if (PersistentHardwareCacheService.TryReadMachineStable<NetworkTransitionState>(
                    PersistentKey, CacheTtl, out var persisted) && persisted != null)
            {
                lock (Gate)
                {
                    if (generation == _generation)
                    {
                        _cache = persisted;
                        _cacheAt = DateTime.UtcNow;
                        LogService.Info("performance", "NETWORK_TRANSITION_PERSISTENT_HIT");
                        return persisted;
                    }
                }
                continue;
            }

            var fresh = await LoadAsync(generation).ConfigureAwait(false);
            lock (Gate)
            {
                if (generation == _generation)
                    return fresh;
            }
            // A configuration change invalidated this scan. Its old output
            // must not be returned as a fresh result to a waiting caller.
        }
        throw new InvalidOperationException(
            "Network transition state changed repeatedly while loading; retry the read.");
    }
}

