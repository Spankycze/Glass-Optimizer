using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareSnapshotService
{

    public static async Task<HardwareSnapshot> GetAsyncPhase2(bool forceRefresh, CancellationToken token)
    {
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                long generation;
                lock (SnapshotLock)
                {
                    if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < Ttl)
                        return _cache;
                    generation = _generation;
                }

                var overviewTask = SystemInfoService.GetSnapshotAsync(forceRefresh);
                var gpuTask = GpuDriverService.DetectPrimaryGpuAsync(token);
                var devicesTask = GetPresentDevicesAsync(forceRefresh, generation, token);
                await Task.WhenAll(overviewTask, gpuTask, devicesTask).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var snapshot = new HardwareSnapshot(await overviewTask, await gpuTask, await devicesTask,
                    Environment.OSVersion.Version.Build, DateTime.UtcNow);
                lock (SnapshotLock)
                {
                    if (generation != _generation)
                    {
                        // A device was connected/removed during this scan.
                        // Start over rather than republishing stale hardware.
                        LogService.Info("hardware", "HARDWARE_SNAPSHOT_RETRY reason=pnp-generation-changed");
                        continue;
                    }
                    _cache = snapshot;
                    _cacheAt = DateTime.UtcNow;
                }
                return snapshot;
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
