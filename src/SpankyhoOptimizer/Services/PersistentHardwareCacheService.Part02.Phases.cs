using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class PersistentHardwareCacheService
{

    internal static void RunMachineStableMemoryCacheSmokePhase(string key)
    {
        try
        {
            WriteMachineStable(key, "v1");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (!TryReadMachineStable<string>(key, TimeSpan.FromMinutes(1), out var first) || first != "v1")
                throw new InvalidOperationException("Machine-stable memory cache did not return the written value.");
            long memoryMs = sw.ElapsedMilliseconds;

            if (!BackdateForSmoke(key, TimeSpan.FromMinutes(2)))
                throw new InvalidOperationException("Machine-stable memory cache smoke could not backdate the cache.");
            if (TryReadMachineStable<string>(key, TimeSpan.FromMinutes(1), out _))
                throw new InvalidOperationException("Backdated machine-stable cache incorrectly survived through memory.");

            WriteMachineStable(key, "v2");
            Remove(key);
            if (TryReadMachineStable<string>(key, TimeSpan.FromMinutes(1), out _))
                throw new InvalidOperationException("Removed machine-stable cache incorrectly survived through memory.");

            // A crashed atomic replace can leave a unique sidecar; the next
            // write reclaims only clearly stale ones and never a live writer's.
            string path = PathFor(key);
            string staleSidecar = path + ".tmp." + new string('c', 32);
            string liveSidecar = path + ".tmp." + new string('d', 32);
            File.WriteAllText(staleSidecar, "crashed-writer");
            File.SetLastWriteTimeUtc(staleSidecar, DateTime.UtcNow.AddMinutes(-30));
            File.WriteAllText(liveSidecar, "live-writer");
            WriteMachineStable(key, "v3");
            if (File.Exists(staleSidecar) || !File.Exists(liveSidecar))
                throw new InvalidOperationException(
                    "Hardware cache kept a crashed sidecar or removed a live writer's sidecar.");

            // Remove must clear both the legacy fixed .tmp and every unique sidecar.
            string legacySibling = path + ".tmp";
            File.WriteAllText(legacySibling, "legacy-temp");
            Remove(key);
            if (File.Exists(legacySibling) || File.Exists(liveSidecar) || File.Exists(path))
                throw new InvalidOperationException("Removed machine-stable cache left an orphaned temp sibling.");

            LogService.Info("performance",
                $"MACHINE_STABLE_MEMORY_CACHE_SMOKE_OK memoryMs={memoryMs} " +
                "orphanTempCleaned=true liveSidecarPreserved=true uniqueSidecarWrites=true");
        }
        finally
        {
            Remove(key);
        }
    }
}
