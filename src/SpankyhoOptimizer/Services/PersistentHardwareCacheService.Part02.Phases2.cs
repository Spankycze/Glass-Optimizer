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

    internal static void RunIsolatedPersistenceSmokePhase2(string root, string key)
    {
        try
        {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, key + ".json");
            var savedUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(
                new CacheEnvelope<string>(savedUtc, MachineStableFingerprint.Value, "v1"), JsonOptions);
            File.WriteAllText(path, json);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var envelope = JsonSerializer.Deserialize<CacheEnvelope<string>>(
                File.ReadAllText(path), JsonOptions);
            long readMs = sw.ElapsedMilliseconds;
            if (envelope == null ||
                envelope.Value != "v1" ||
                !string.Equals(envelope.Fingerprint, MachineStableFingerprint.Value, StringComparison.Ordinal) ||
                !IsValidCacheAge(DateTime.UtcNow - envelope.SavedUtc, TimeSpan.FromMinutes(1)) ||
                IsValidCacheAge(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1)) ||
                readMs > 150)
                throw new InvalidOperationException(
                    "Isolated machine-stable cache round-trip/fingerprint/age contract failed.");

            File.Delete(path);
            if (File.Exists(path) || Directory.GetFiles(root).Length != 0)
                throw new InvalidOperationException("Isolated machine-stable cache cleanup failed.");
            LogService.Info("performance",
                "PERSISTENT_HARDWARE_CACHE_ISOLATED_SMOKE_OK writeReadback=true " +
                "fingerprintBound=true ageBound=true cleanup=true actualUserCacheTouched=false " +
                "readMs=" + readMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
