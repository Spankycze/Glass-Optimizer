using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareSnapshotService
{

    private static async Task<IReadOnlyList<DeviceInfo>> GetPresentDevicesAsyncPhase(bool forceRefresh, long generation, CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (!forceRefresh &&
            PersistentHardwareCacheService.TryReadMachineStable<DeviceInfo[]>(
                PresentDevicesPersistentKey, PresentDevicesPersistentTtl, out var persisted) &&
            persisted != null)
        {
            LogService.Info("performance", $"PRESENT_DEVICES_CACHE hit=true count={persisted.Length} ms={sw.ElapsedMilliseconds}");
            return persisted;
        }

        var devices = await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _presentDeviceScanCount);
            // Hardware inventory is an authoritative snapshot. Do not publish a
            // managed fallback as if it were the same generation when NativeCore
            // is unavailable or its ABI result is invalid; callers must retry or
            // surface the unavailable state instead of caching incomplete data.
            var nativeDevices = RustNativeCore.TryGetPresentDevices();
            if (nativeDevices is null)
                throw new InvalidOperationException("NativeCore hardware snapshot is unavailable.");
            return nativeDevices.Where(x => x.Present).ToArray();
        }, token).ConfigureAwait(false);

        // The native scan can take ~100ms. If PnP changed mid-scan, never
        // resurrect its old inventory in the persistent cache. Serialize
        // the file commit with invalidation/removal of that same cache key.
        lock (SnapshotLock)
        {
            if (generation == _generation)
                PersistentHardwareCacheService.WriteMachineStable(PresentDevicesPersistentKey, devices);
        }
        LogService.Info("performance", $"PRESENT_DEVICES_CACHE hit=false count={devices.Length} ms={sw.ElapsedMilliseconds}");
        return devices;
    }
}

