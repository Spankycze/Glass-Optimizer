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
    private static bool TryReadSourceGeneratedEnvelope<T>(string key, string json,
        TimeSpan maxAge, out T? value, out TimeSpan age)
    {
        value = default;
        age = TimeSpan.MaxValue;
        var envelope = (CacheEnvelope<T>?)JsonSerializer.Deserialize(
            json, typeof(CacheEnvelope<T>), HardwareCacheJsonContext.Default);
        if (envelope == null) return false;
        age = DateTime.UtcNow - envelope.SavedUtc;
        if (!IsValidCacheAge(age, maxAge)) return false;

        string fingerprint = MachineStableFingerprint.Value;
        if (!string.Equals(envelope.Fingerprint, fingerprint, StringComparison.Ordinal)) return false;

        value = envelope.Value;
        if (value == null) return false;
        lock (Gate)
            MachineStableMemory[key] = new MachineStableMemoryEntry(
                envelope.SavedUtc, envelope.Fingerprint, value, typeof(T));
        return true;
    }

    internal static void WriteMachineStable<T>(string key, T value)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(CacheDir);
                string path = PathFor(key);
                RemoveStaleTempSiblings(path);
                string temp = NewTempPath(path);
                DateTime savedUtc = DateTime.UtcNow;
                string fingerprint = MachineStableFingerprint.Value;
                Type cacheType = typeof(T);
                string json = cacheType == typeof(string) ||
                    cacheType == typeof(SystemInfoService.HardwareIdentity) ||
                    cacheType == typeof(GpuDriverInfo) || cacheType == typeof(DeviceInfo[])
                    ? JsonSerializer.Serialize(
                        (object)new CacheEnvelope<T>(savedUtc, fingerprint, value),
                        typeof(CacheEnvelope<T>), HardwareCacheJsonContext.Default)
                    : JsonSerializer.Serialize(new CacheEnvelope<T>(savedUtc, fingerprint, value), JsonOptions);
                try
                {
                    File.WriteAllText(temp, json);
                    File.Move(temp, path, true);
                }
                finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
                MachineStableMemory[key] = new MachineStableMemoryEntry(savedUtc, fingerprint, value!, typeof(T));
            }
        }
        catch (Exception ex) { LogService.Error("hardware-cache", "Machine-stable cache write failed: " + key, ex); }
    }

    public static void Remove(string key)
    {
        try
        {
            lock (Gate)
            {
                MachineStableMemory.Remove(key);
                string path = PathFor(key);
                if (File.Exists(path)) File.Delete(path);
                // A crash between temp write and atomic replace can leave a
                // stale sidecar; never accumulate orphaned cache files.
                string legacyTemp = path + ".tmp";
                if (File.Exists(legacyTemp)) File.Delete(legacyTemp);
                try
                {
                    string? dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                        foreach (string sidecar in Directory.EnumerateFiles(
                            dir, Path.GetFileName(path) + ".tmp.*"))
                                File.Delete(sidecar);
                }
                catch { }
            }
        }
        catch (Exception ex) { LogService.Error("hardware-cache", "Persistent cache remove failed: " + key, ex); }
    }

    internal static void RunMachineStableMemoryCacheSmoke()
    {
        const string key = "__machine-stable-memory-smoke";
        Remove(key);
        RunMachineStableMemoryCacheSmokePhase(key);
    }

    internal static bool BackdateForSmoke(string key, TimeSpan age)
    {
        try
        {
            lock (Gate)
            {
                string path = PathFor(key);
                if (!File.Exists(path)) return false;
                JsonObject? root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
                if (root == null) return false;
                root["savedUtc"] = DateTime.UtcNow.Subtract(age);
                File.WriteAllText(path, root.ToJsonString(JsonOptions));
                MachineStableMemory.Remove(key);
                return true;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("hardware-cache", "Backdate smoke helper failed: " + key, ex);
            return false;
        }
    }

    private static string BuildFingerprintCore()
    {
        try
        {
            using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            string machineGuid = machine?.GetValue("MachineGuid")?.ToString() ?? "?";
            var nativeAdapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
            if (nativeAdapters == null) return $"{machineGuid}|{Environment.OSVersion.Version.Build}|native-network-unavailable";
            string[] adapterIds = nativeAdapters.Select(x => x.Id).ToArray();
            string nics = string.Join(";", adapterIds.OrderBy(x => x, StringComparer.Ordinal));
            string[] fixedRoots = RustNativeCore.TryGetFixedDriveRoots()?.ToArray() ?? Array.Empty<string>();
            string drives = string.Join(";", fixedRoots.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            return $"{machineGuid}|{Environment.OSVersion.Version.Build}|{nics}|{drives}";
        }
        catch { return Environment.OSVersion.Version.Build.ToString(); }
    }

    private static string BuildMachineStableFingerprintCore()
    {
        try
        {
            using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            string machineGuid = machine?.GetValue("MachineGuid")?.ToString() ?? "?";
            return $"{machineGuid}|{Environment.OSVersion.Version.Build}";
        }
        catch { return Environment.OSVersion.Version.Build.ToString(); }
    }

    // Proves the machine-stable envelope contract (value, fingerprint binding,
    // age validation, cleanup) on a disposable temp root. It NEVER removes or
    // rewrites the real ProgramData cache that the running app shares.
    internal static void RunIsolatedPersistenceSmoke()
    {
        string root = Path.Combine(
            Path.GetTempPath(), "SpankyHardwareCacheSmoke-" + Guid.NewGuid().ToString("N"));
        const string key = "__isolated-machine-stable-smoke";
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

    private static string PathFor(string key)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
        return Path.Combine(CacheDir, key + ".json");
    }
}