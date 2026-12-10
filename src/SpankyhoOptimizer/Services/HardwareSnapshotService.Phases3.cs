using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareSnapshotService
{

    internal static async Task RunMemoryTrimPersistentCacheSmokeAsyncPhase(CancellationToken token)
    {
        Invalidate();
        int scansBefore = PresentDeviceScanCountForDiagnostics;
        var fresh = await GetAsync(false, token).ConfigureAwait(false);
        int scansAfterFresh = PresentDeviceScanCountForDiagnostics;
        if (scansAfterFresh != scansBefore + 1 || fresh.Devices.Count == 0)
            throw new InvalidOperationException($"Hardware memory-trim smoke failed to establish fresh snapshot: before={scansBefore} after={scansAfterFresh} devices={fresh.Devices.Count}.");

        TrimMemoryCache();
        var persisted = await GetAsync(false, token).ConfigureAwait(false);
        int scansAfterTrimReload = PresentDeviceScanCountForDiagnostics;
        if (scansAfterTrimReload != scansAfterFresh)
            throw new InvalidOperationException($"Memory trim dropped persistent present-device cache: freshScans={scansAfterFresh} afterTrim={scansAfterTrimReload}.");
        if (persisted.Devices.Count != fresh.Devices.Count)
            throw new InvalidOperationException($"Hardware memory-trim snapshot count mismatch: fresh={fresh.Devices.Count} persisted={persisted.Devices.Count}.");

        // Simulate a startup-settle PnP notification: invalidate the in-memory
        // inventory/generation but retain valid persistent device data.
        long staleGeneration;
        lock (SnapshotLock) staleGeneration = _generation;
        InvalidateVolatile(dropPersistentDevices: false);
        lock (SnapshotLock)
        {
            if (_generation == staleGeneration || _cache != null)
                throw new InvalidOperationException("PnP generation did not invalidate the active hardware snapshot.");
        }
        var afterPnp = await GetAsync(false, token).ConfigureAwait(false);
        if (ReferenceEquals(afterPnp, persisted) ||
            afterPnp.Devices.Count != persisted.Devices.Count ||
            PresentDeviceScanCountForDiagnostics != scansAfterTrimReload)
            throw new InvalidOperationException("PnP memory invalidation lost the reusable persisted device snapshot.");

        LogService.Info("performance", $"HARDWARE_MEMORY_TRIM_CACHE_SMOKE_OK devices={fresh.Devices.Count} nativeScans={scansAfterTrimReload - scansBefore} pnpGenerationChanged=true persistentRetained=true");
    }
}

