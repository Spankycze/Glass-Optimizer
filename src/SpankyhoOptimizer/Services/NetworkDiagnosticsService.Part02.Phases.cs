using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class NetworkDiagnosticsService
{

    internal static async Task VerifyCacheReadOnlyAsyncPhase(CancellationToken token, string loopback)
    {
        try
        {
            var normal = await MeasureAsync(loopback, samples: 2, token: token, intervalMs: 0);
            var repeated = await MeasureAsync(loopback, samples: 2, token: token, intervalMs: 0);
            if (!ReferenceEquals(normal, repeated))
                throw new InvalidOperationException("Network same-key cache missed.");

            var paced = await MeasureAsync(loopback, samples: 2, token: token, intervalMs: 5);
            var larger = await MeasureAsync(loopback, samples: 3, token: token, intervalMs: 0);
            if (ReferenceEquals(normal, paced) || ReferenceEquals(normal, larger))
                throw new InvalidOperationException("Network cache conflated distinct probe configurations.");

            var normalAgain = await MeasureAsync(loopback, samples: 2, token: token, intervalMs: 0);
            if (!ReferenceEquals(normal, normalAgain))
                throw new InvalidOperationException("Network cache evicted an unrelated fresh key.");

            // Concurrent equal-key callers must share the serialized result.
            var concurrent = await Task.WhenAll(
                MeasureAsync(loopback, samples: 4, token: token, intervalMs: 3),
                MeasureAsync(loopback, samples: 4, token: token, intervalMs: 3));
            if (!ReferenceEquals(concurrent[0], concurrent[1]))
                throw new InvalidOperationException("Network concurrent callers repeated a probe.");

            Invalidate();
            var fresh = await MeasureAsync(loopback, samples: 2, token: token, intervalMs: 0);
            if (ReferenceEquals(normal, fresh))
                throw new InvalidOperationException("Network invalidation kept stale data.");

            using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
            cancelled.Cancel();
            bool observedCancellation = false;
            try
            {
                _ = await MeasureAsync(loopback, samples: 2, token: cancelled.Token, intervalMs: 0);
            }
            catch (OperationCanceledException) { observedCancellation = true; }
            if (!observedCancellation)
                throw new InvalidOperationException("Network cache returned a result after cancellation.");

            // Cancelling one same-key waiter must not abort the owner or
            // prevent the other caller from caching a successful result.
            Invalidate();
            var owner = MeasureAsync(loopback, samples: 7, token: token, intervalMs: 15);
            using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var waiter = MeasureAsync(loopback, samples: 7,
                token: waiterCancellation.Token, intervalMs: 15);
            waiterCancellation.Cancel();
            observedCancellation = false;
            try { _ = await waiter.ConfigureAwait(false); }
            catch (OperationCanceledException) { observedCancellation = true; }
            if (!observedCancellation)
                throw new InvalidOperationException("Network queued same-key waiter ignored cancellation.");
            var owned = await owner.ConfigureAwait(false);
            var cachedOwned = await MeasureAsync(loopback, samples: 7,
                token: token, intervalMs: 15).ConfigureAwait(false);
            if (!ReferenceEquals(owned, cachedOwned))
                throw new InvalidOperationException("Cancelled network waiter poisoned owner cache.");

            // Bound both successful-result cache and transient gate lifetime.
            Invalidate();
            var burst = new Task<NetworkLatencyReport>[12];
            for (int i = 0; i < burst.Length; i++)
                burst[i] = MeasureAsync(loopback, samples: i + 1,
                    token: token, intervalMs: 0);
            _ = await Task.WhenAll(burst).ConfigureAwait(false);
            lock (CacheLock)
            {
                if (KeyGates.Count != 0 || Cache.Count > CacheLimit)
                    throw new InvalidOperationException(
                        $"Network transient gate/cache leaked: gates={KeyGates.Count} cache={Cache.Count}");
            }

            LogService.Info("network",
                "NETWORK_CACHE_READONLY_SMOKE_OK multiKey=true concurrentSingleFlight=true invalidate=true cancel=true loopback=true");
        }
        finally { Invalidate(); }
    }
}
