using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsFeatureStateService
{

    private static async Task<IReadOnlyDictionary<string, bool>> GetStatesAsyncPhase(CancellationToken token)
    {
        try
        {
            if (_cache != null && DateTime.UtcNow - _cacheAt < Ttl) return _cache;
            string edition = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "")?.ToString() ?? string.Empty;
            bool homeEdition = edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
            string[] features = homeEdition
                ? new[] { "VirtualMachinePlatform", "HypervisorPlatform", "SMB1Protocol" }
                : new[] { "Microsoft-Hyper-V-All", "VirtualMachinePlatform", "HypervisorPlatform", "SMB1Protocol" };

            if (PersistentHardwareCacheService.TryReadMachineStable<Dictionary<string, bool>>(PersistentKey, PersistentTtl, out var persisted) && persisted != null)
            {
                var cached = new Dictionary<string, bool>(persisted, StringComparer.OrdinalIgnoreCase);
                if (homeEdition) cached["Microsoft-Hyper-V-All"] = false;
                _cache = cached; _cacheAt = DateTime.UtcNow;
                return cached;
            }
            var map = await ReadClientSnapshotNativeAsync().WaitAsync(token).ConfigureAwait(false);
            if (homeEdition) map["Microsoft-Hyper-V-All"] = false;

            var missing = features.Where(name => !map.ContainsKey(name)).ToArray();
            if (missing.Length > 0)
            {
                var tasks = missing.Select(async name => (name, result: await ProcessRunner.RunAsync(
                    "dism.exe", $"/Online /Get-FeatureInfo /FeatureName:{name} /English", TimeSpan.FromSeconds(20), token))).ToArray();
                foreach (var item in await Task.WhenAll(tasks).ConfigureAwait(false))
                {
                    if (!item.result.Success) { map[item.name] = false; continue; }
                    string output = item.result.StdOut ?? string.Empty;
                    bool enabled = output.IndexOf("State : Enabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   output.IndexOf("State : Enable Pending", StringComparison.OrdinalIgnoreCase) >= 0;
                    map[item.name] = enabled;
                }
            }

            if (map.Count > 0) PersistentHardwareCacheService.WriteMachineStable(PersistentKey, map);
            _cache = map; _cacheAt = DateTime.UtcNow;
            return map;
        }
        finally { Gate.Release(); }
    }
}
