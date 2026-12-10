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
    internal sealed record CacheEnvelope<T>(DateTime SavedUtc, string Fingerprint, T Value);
    private sealed record MachineStableMemoryEntry(DateTime SavedUtc, string Fingerprint, object Value, Type ValueType);
    private static readonly object Gate = new();
    private static readonly Dictionary<string, MachineStableMemoryEntry> MachineStableMemory = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<string> Fingerprint = new(BuildFingerprintCore, isThreadSafe: true);
    private static readonly Lazy<string> MachineStableFingerprint = new(BuildMachineStableFingerprintCore, isThreadSafe: true);
    // Source-generated System.Text.Json metadata still pays a noticeable first-use
    // initialization cost (~22 ms). Warm only the metadata graph off the UI thread;
    // no file/registry/WMI work is performed here.
    private static int _jsonMetadataWarmQueued;
    private static string CacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "HardwareCache");

    internal static void QueueJsonMetadataWarmup()
    {
        if (System.Threading.Interlocked.Exchange(ref _jsonMetadataWarmQueued, 1) != 0) return;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                _ = HardwareCacheJsonContext.Default.CacheEnvelopeHardwareIdentity;
                _ = HardwareCacheJsonContext.Default.GetTypeInfo(typeof(CacheEnvelope<string>));
                _ = HardwareCacheJsonContext.Default.GetTypeInfo(typeof(CacheEnvelope<GpuDriverInfo>));
                _ = HardwareCacheJsonContext.Default.GetTypeInfo(typeof(CacheEnvelope<DeviceInfo[]>));
            }
            catch (Exception ex)
            {
                LogService.Error("hardware-cache", "JSON metadata warmup failed", ex);
            }
        });
    }

    internal static bool IsValidCacheAge(TimeSpan age, TimeSpan maxAge) =>
        age >= TimeSpan.Zero && age <= maxAge;

    public static bool TryRead<T>(string key, TimeSpan maxAge, out T? value)
    {
        value = default;
        try
        {
            string path = PathFor(key);
            if (!File.Exists(path)) return false;
            var envelope = JsonSerializer.Deserialize<CacheEnvelope<T>>(File.ReadAllText(path), JsonOptions);
            if (envelope == null || !IsValidCacheAge(DateTime.UtcNow - envelope.SavedUtc, maxAge)) return false;
            if (!string.Equals(envelope.Fingerprint, Fingerprint.Value, StringComparison.Ordinal)) return false;
            value = envelope.Value;
            return value != null;
        }
        catch { return false; }
    }
    // A shared fixed ".tmp" name let the GUI and a RuntimeHost overwrite or
    // move each other's in-flight payload for the same cache key. Unique
    // sidecars keep each writer atomic across processes.
    private static string NewTempPath(string path) =>
        path + ".tmp." + Guid.NewGuid().ToString("N");

    // Only reclaim sidecars that no live writer can still own.
    private static void RemoveStaleTempSiblings(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            foreach (string stale in Directory.EnumerateFiles(dir, Path.GetFileName(path) + ".tmp.*"))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stale) > TimeSpan.FromMinutes(10))
                        File.Delete(stale);
                }
                catch { }
            }
        }
        catch { }
    }

    public static void Write<T>(string key, T value)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(CacheDir);
                string path = PathFor(key);
                RemoveStaleTempSiblings(path);
                string temp = NewTempPath(path);
                try
                {
                    File.WriteAllText(temp, JsonSerializer.Serialize(new CacheEnvelope<T>(DateTime.UtcNow, Fingerprint.Value, value), JsonOptions));
                    File.Move(temp, path, true);
                }
                finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
            }
        }
        catch (Exception ex) { LogService.Error("hardware-cache", "Persistent cache write failed: " + key, ex); }
    }

    internal static bool TryReadMachineStable<T>(string key, TimeSpan maxAge, out T? value)
        => TryReadMachineStable(key, maxAge, out value, out _);

    internal static bool TryReadMachineStable<T>(string key, TimeSpan maxAge, out T? value, out TimeSpan age)
    {
        value = default;
        age = TimeSpan.MaxValue;
        try
        {
            lock (Gate)
            {
                if (MachineStableMemory.TryGetValue(key, out var cached) &&
                    cached.ValueType == typeof(T))
                {
                    age = DateTime.UtcNow - cached.SavedUtc;
                    if (IsValidCacheAge(age, maxAge) &&
                        string.Equals(cached.Fingerprint, MachineStableFingerprint.Value, StringComparison.Ordinal))
                    {
                        value = (T)cached.Value;
                        return value != null;
                    }
                    MachineStableMemory.Remove(key);
                }
            }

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
        catch { return false; }
    }


}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PersistentHardwareCacheService.CacheEnvelope<SystemInfoService.HardwareIdentity>))]
[JsonSerializable(typeof(PersistentHardwareCacheService.CacheEnvelope<string>))]
[JsonSerializable(typeof(PersistentHardwareCacheService.CacheEnvelope<GpuDriverInfo>))]
[JsonSerializable(typeof(PersistentHardwareCacheService.CacheEnvelope<DeviceInfo[]>))]
internal partial class HardwareCacheJsonContext : JsonSerializerContext
{
}
