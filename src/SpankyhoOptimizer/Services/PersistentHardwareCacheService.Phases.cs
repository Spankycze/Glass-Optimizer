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

    internal static bool TryReadMachineStableDiskPhase<T>(string key, TimeSpan maxAge, out T? value, out TimeSpan age)
    {
        value = default;
        age = TimeSpan.MaxValue;
            // A hot memory-cache hit needs no Stopwatch allocation or file timing.
            // Start measuring only on the cold disk fallback path.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string path = PathFor(key);
            long pathMs = sw.ElapsedMilliseconds;
            if (!File.Exists(path)) return false;
            long existsMs = sw.ElapsedMilliseconds;

            string json = File.ReadAllText(path);
            long readMs = sw.ElapsedMilliseconds;

            if (typeof(T) == typeof(SystemInfoService.HardwareIdentity) ||
                typeof(T) == typeof(GpuDriverInfo) || typeof(T) == typeof(DeviceInfo[]))
                return TryReadSourceGeneratedEnvelope<T>(key, json, maxAge, out value, out age);

            if (typeof(T) == typeof(string))
            {
                using var document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;
                if (!root.TryGetProperty("savedUtc", out var savedUtcElement) ||
                    !root.TryGetProperty("fingerprint", out var fingerprintElement) ||
                    !root.TryGetProperty("value", out var valueElement) ||
                    !savedUtcElement.TryGetDateTime(out DateTime savedUtc))
                    return false;

                string? cachedFingerprint = fingerprintElement.GetString();
                string? cachedValue = valueElement.GetString();
                long jsonMs = sw.ElapsedMilliseconds;
                if (cachedFingerprint == null || cachedValue == null) return false;
                age = DateTime.UtcNow - savedUtc;
                if (!IsValidCacheAge(age, maxAge)) return false;

                string fingerprint = MachineStableFingerprint.Value;
                long fingerprintMs = sw.ElapsedMilliseconds;
                if (!string.Equals(cachedFingerprint, fingerprint, StringComparison.Ordinal)) return false;

                value = (T)(object)cachedValue;
                lock (Gate)
                    MachineStableMemory[key] = new MachineStableMemoryEntry(savedUtc, cachedFingerprint, cachedValue, typeof(T));
                if (key == "bcd-current-v1")
                    LogService.Info("performance",
                        $"BCD_CACHE_READ_PHASE pathMs={pathMs} existsMs={existsMs - pathMs} readMs={readMs - existsMs} jsonMs={jsonMs - readMs} fingerprintMs={fingerprintMs - jsonMs} totalMs={sw.ElapsedMilliseconds}");
                return value != null;
            }

            var envelope = JsonSerializer.Deserialize<CacheEnvelope<T>>(json, JsonOptions);
            if (envelope == null) return false;
            age = DateTime.UtcNow - envelope.SavedUtc;
            if (!IsValidCacheAge(age, maxAge)) return false;

            string genericFingerprint = MachineStableFingerprint.Value;
            if (!string.Equals(envelope.Fingerprint, genericFingerprint, StringComparison.Ordinal)) return false;
            value = envelope.Value;
            if (value != null)
            {
                lock (Gate)
                    MachineStableMemory[key] = new MachineStableMemoryEntry(envelope.SavedUtc, envelope.Fingerprint, value, typeof(T));
            }
            return value != null;
    }
}

