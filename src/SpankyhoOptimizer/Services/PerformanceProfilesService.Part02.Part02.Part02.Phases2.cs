using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    public static Task<IReadOnlyDictionary<string, string>> GetNicCapabilitiesAsyncPhase(CancellationToken token, Task<IReadOnlyDictionary<string, string>> shared)
    {
        lock (NicCacheLock)
        {
            // Capability discovery is WMI/CIM-heavy (~150-200 ms on the target machine). Mutations explicitly invalidate this cache,
            // so keep a longer warm window to make repeated Network navigation effectively free.
            if (_nicCapabilityCache != null && DateTime.UtcNow - _nicCapabilityAt < TimeSpan.FromMinutes(10))
            {
                if (CachedNicAdapterStillActive(_nicCapabilityCache))
                    return Task.FromResult(_nicCapabilityCache);
                _nicCapabilityCache = null;
                _nicCapabilityAt = default;
            }

            if (!_nicCapabilityPersistentChecked)
            {
                _nicCapabilityPersistentChecked = true;
                if (PersistentHardwareCacheService.TryReadMachineStable<Dictionary<string, string>>(
                        NicCapabilityPersistentKey, NicCapabilityPersistentTtl, out var persisted) &&
                    persisted is { Count: > 0 })
                {
                    var cached = new Dictionary<string, string>(persisted, StringComparer.OrdinalIgnoreCase);
                    if (CachedNicAdapterStillActive(cached))
                    {
                        _nicCapabilityCache = cached;
                        _nicCapabilityAt = DateTime.UtcNow;
                        LogService.Info("performance", $"NIC_CAPABILITY_PERSISTENT_HIT count={cached.Count}");
                        return Task.FromResult<IReadOnlyDictionary<string, string>>(cached);
                    }
                    NativeNicTuningService.InvalidateAdvancedPropertyCache();
        PersistentHardwareCacheService.Remove(NicCapabilityPersistentKey);
                    LogService.Info("performance", "NIC_CAPABILITY_PERSISTENT_STALE adapterChanged=true");
                }
            }

            if (_nicCapabilityInFlight == null)
            {
                int generation = _nicCapabilityGeneration;
                _nicCapabilityInFlight = LoadNicCapabilitiesSharedAsync(generation);
            }
            shared = _nicCapabilityInFlight;
        }

        return token.CanBeCanceled ? shared.WaitAsync(token) : shared;
    }
}
