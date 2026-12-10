using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class NativeSystemProbeService
{

    private static Dictionary<string, (string Provider, string Version)> ReadDiskDriversPhase()
    {
        lock (ProbeCacheLock)
            if (_diskDriverCache != null && DateTime.UtcNow - _diskDriverCacheAt < TimeSpan.FromMinutes(10))
                return _diskDriverCache;

        if (PersistentHardwareCacheService.TryReadMachineStable<DiskDriverMetadata[]>(
                PersistentDiskDriverKey, PersistentDiskDriverTtl, out var persisted) &&
            persisted is { Length: > 0 })
        {
            var persistedMap = persisted
                .Where(x => !string.IsNullOrWhiteSpace(x.DeviceId))
                .GroupBy(x => x.DeviceId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => (g.First().Provider ?? string.Empty, g.First().Version ?? string.Empty),
                    StringComparer.OrdinalIgnoreCase);

            if (persistedMap.Count > 0)
            {
                lock (ProbeCacheLock)
                {
                    _diskDriverCache = persistedMap;
                    _diskDriverCacheAt = DateTime.UtcNow;
                }
                LogService.Info("performance", $"STORAGE_DRIVER_PERSISTENT_HIT count={persistedMap.Count}");
                return persistedMap;
            }
        }

        var map = new Dictionary<string, (string Provider, string Version)>(StringComparer.OrdinalIgnoreCase);
        var nativeDrivers = RustNativeCore.TryGetDeviceInventory("DiskDrive")
            ?? RustNativeCore.TryGetDriverInventory();
        if (nativeDrivers is null)
            LogService.Error("storage", "Disk driver metadata unavailable: NativeCore inventory failed closed.");
        else
            foreach (var driver in nativeDrivers)
                if (string.Equals(driver.DeviceClass, "DiskDrive", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(driver.DeviceId))
                    map[driver.DeviceId] = (driver.Provider, driver.Version);

        if (map.Count > 0)
        {
            PersistentHardwareCacheService.WriteMachineStable(
                PersistentDiskDriverKey,
                map.Select(x => new DiskDriverMetadata(x.Key, x.Value.Provider, x.Value.Version)).ToArray());
        }

        lock (ProbeCacheLock)
        {
            _diskDriverCache = map;
            _diskDriverCacheAt = DateTime.UtcNow;
        }
        return map;
    }
}

