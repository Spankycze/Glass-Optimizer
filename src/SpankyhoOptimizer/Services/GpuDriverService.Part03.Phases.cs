using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{

    public static async Task<GpuDriverInfo?> DetectPrimaryGpuAsyncPhase(CancellationToken token, bool forceRefresh, long generation)
    {
        try
        {
            if (generation != DetectionCacheGeneration) return null;
            lock (DetectionCacheLock)
            {
                if (!forceRefresh && _gpuCache != null && DateTime.UtcNow - _gpuCacheAt < TimeSpan.FromMinutes(10))
                    return _gpuCache;
            }
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var drivers = RustNativeCore.TryGetDeviceInventory("Display", token)
                    ?? RustNativeCore.TryGetDriverInventory(token);
                if (drivers == null) return null;
                foreach (var item in drivers)
                {
                    token.ThrowIfCancellationRequested();
                    if (!item.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase) ||
                        item.ErrorCode != 0 || string.IsNullOrWhiteSpace(item.Name) ||
                        item.Name.Contains("Microsoft Basic Display", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string name = item.Name.Trim();
                    string raw = string.IsNullOrWhiteSpace(item.Version) ? "?" : item.Version.Trim();
                    string vendor = name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" :
                        name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD" :
                        name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" :
                        string.IsNullOrWhiteSpace(item.Manufacturer) ? "Unknown" : item.Manufacturer.Trim();
                    DateTime? date = null;
                    if (item.DateFileTime > 0)
                    {
                        try { date = DateTime.FromFileTimeUtc(item.DateFileTime).ToLocalTime(); }
                        catch (ArgumentOutOfRangeException) { }
                    }
                    return new GpuDriverInfo(name, vendor, raw, NormalizeVersion(vendor, raw), date);
                }
                return null;
            }, token).ConfigureAwait(false);
            if (result == null) return null;
            lock (DetectionCacheLock)
            {
                if (generation != DetectionCacheGeneration) return null;
                // Commit both caches under the same lock that PnP invalidation
                // uses, so an old scan cannot restore a removed cache file.
                PersistentHardwareCacheService.WriteMachineStable("gpu-primary", result);
                _gpuCache = result;
                _gpuCacheAt = DateTime.UtcNow;
            }
            return result;
        }
        finally { DetectionGate.Release(); }
    }
}
