using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NetworkTransitionStateService
{

    internal static async Task RunSingleFlightSmokeAsyncPhase(CancellationToken token)
    {
        lock (Gate)
        {
            _cache = null;
            _cacheAt = default;
            _inFlight = null;
        }

        int beforePersistent = LoadCountForDiagnostics;
        var persistentSw = System.Diagnostics.Stopwatch.StartNew();
        var diskReaders = Enumerable.Range(0, 8).Select(_ => GetAsync(token)).ToArray();
        var restored = await Task.WhenAll(diskReaders).ConfigureAwait(false);
        persistentSw.Stop();
        var persisted = restored[0];
        if (persisted == null || restored.Any(x => !ReferenceEquals(x, persisted)))
            throw new InvalidOperationException("Network transition concurrent disk reads did not share one snapshot.");
        if (LoadCountForDiagnostics != beforePersistent)
            throw new InvalidOperationException("Network transition persistent cache unexpectedly triggered a fresh load.");
        if (persistentSw.ElapsedMilliseconds > 150)
            throw new InvalidOperationException($"Network transition persistent cache is too slow: {persistentSw.ElapsedMilliseconds} ms.");

        LogService.Info($"NETWORK_TRANSITION_SINGLEFLIGHT_SMOKE_OK loads=1 persistentMs={persistentSw.ElapsedMilliseconds} sharedDiskReaders=8");
    }
}
