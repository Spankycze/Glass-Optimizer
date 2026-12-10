using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInsightService
{

    public static async Task<IReadOnlyList<StorageDeviceInsight>> GetStorageAsyncPhase(CancellationToken token, bool forceRefresh)
    {
        try
        {
            lock (StorageCacheLock)
                if (!forceRefresh && _storageCache != null && DateTime.UtcNow - _storageCacheAt < TimeSpan.FromMinutes(2)) return _storageCache;

            return await Task.Run<IReadOnlyList<StorageDeviceInsight>>(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!forceRefresh && PersistentHardwareCacheService.TryRead<StorageDeviceInsight[]>("storage-devices-v2", TimeSpan.FromMinutes(15), out var persisted) && persisted != null)
                {
                    lock (StorageCacheLock) { _storageCache = persisted; _storageCacheAt = DateTime.UtcNow; }
                    return persisted;
                }
                var native = NativeSystemProbeService.ReadStorage();
                var result = new StorageDeviceInsight[native.Count];
                for (int i = 0; i < native.Count; i++)
                {
                    var x = native[i];
                    result[i] = new StorageDeviceInsight(x.Name, x.MediaType, x.BusType, x.Health, x.Operational,
                        x.SizeGb, x.WriteCacheBytes, x.DriverProvider, x.DriverVersion, x.Firmware, x.TemperatureC, x.TrimEnabled);
                }
                lock (StorageCacheLock) { _storageCache = result; _storageCacheAt = DateTime.UtcNow; }
                PersistentHardwareCacheService.Write("storage-devices-v2", result);
                return result;
            }, token).ConfigureAwait(false);
        }
        finally { StorageLoadGate.Release(); }
    }
}
