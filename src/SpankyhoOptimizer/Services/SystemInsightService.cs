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

public sealed record NetworkAdapterInsight(
    string Name, string Description, double SpeedMbps, int Mtu,
    bool RssEnabled, int RssQueues, string DriverProvider,
    string DriverVersion, string AdvancedSummary, string Recommendation);

public sealed record StorageDeviceInsight(
    string Name, string MediaType, string BusType, string Health,
    string Operational, double SizeGb, long WriteCacheBytes,
    string DriverProvider, string DriverVersion, string Firmware,
    double? TemperatureC, bool? TrimEnabled);

public sealed record StartupInsight(
    string Id, string Impact, string SignatureStatus, string Signer,
    bool Protected, string Recommendation, string Reason);

public sealed record StartupInsightCachePayload(
    string Fingerprint, Dictionary<string, StartupInsight> Items);

public static partial class SystemInsightService
{
    static SystemInsightService()
    {
        NetworkChange.NetworkAddressChanged += (_, _) => InvalidateNetworkFromEvent();
        NetworkChange.NetworkAvailabilityChanged += (_, _) => InvalidateNetworkFromEvent();
        PersistentHardwareCacheService.Remove("startup-insights-v1");
    }

    private static IReadOnlyDictionary<string, StartupInsight>? _startupInsightCache;
    private static string _startupInsightFingerprint = string.Empty;
    private static DateTime _startupInsightCacheAt;
    private const string StartupInsightCacheKey = "startup-insights-v1";
    private static readonly object NetworkCacheLock = new();
    private static readonly object StorageCacheLock = new();
    private static readonly SemaphoreSlim NetworkLoadGate = new(1, 1);
    private static readonly SemaphoreSlim StorageLoadGate = new(1, 1);
    private static readonly SemaphoreSlim StartupInsightLoadGate = new(1, 1);
    // Exact inventory identity allows WinUI to render already verified insights
    // at first paint without waiting on deferred low-priority UI batches.
    // The background verifier still recomputes the fingerprint so file changes
    // and expiry are not hidden by this presentation-only fast path.
    private static readonly object StartupInsightUiSnapshotGate = new();
    private static IReadOnlyList<StartupEntry>? _startupInsightUiInventory;
    private static IReadOnlyDictionary<string, StartupInsight>? _startupInsightUiMap;
    private static DateTime _startupInsightUiAtUtc;

    internal static IReadOnlyDictionary<string, StartupInsight>? TryGetStartupInsightsForExactSnapshot(
        IReadOnlyList<StartupEntry> inventory)
    {
        lock (StartupInsightUiSnapshotGate)
            return ReferenceEquals(_startupInsightUiInventory, inventory) &&
                   _startupInsightUiMap != null &&
                   DateTime.UtcNow - _startupInsightUiAtUtc is var age &&
                   age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(2)
                ? _startupInsightUiMap : null;
    }

    private static void RememberStartupInsightUiSnapshot(
        IReadOnlyList<StartupEntry> inventory,
        IReadOnlyDictionary<string, StartupInsight> insights)
    {
        lock (StartupInsightUiSnapshotGate)
        {
            _startupInsightUiInventory = inventory;
            _startupInsightUiMap = insights;
            _startupInsightUiAtUtc = DateTime.UtcNow;
        }
    }
    // Serialized by StartupInsightLoadGate. Signer metadata is independent
    // of the row's Enabled/Command and reusable after unrelated row changes.
    private readonly record struct StartupSignatureEntry(
        long FileStamp, DateTime AtUtc, string Status, string Signer);
    private static readonly Dictionary<string, StartupSignatureEntry> StartupSignatureCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Func<string, (string Status, string Signer)> StartupSignatureReader =
        ReadStartupSignatureMetadata;
    private const int StartupSignatureCacheLimit = 256;
    private static readonly TimeSpan StartupSignatureCacheTtl = TimeSpan.FromMinutes(30);
    private static NetworkAdapterInsight? _networkCache;
    private static DateTime _networkCacheAt;
    private static IReadOnlyList<StorageDeviceInsight>? _storageCache;
    private static DateTime _storageCacheAt;
    private static long _lastNetworkEventTick;

    private static void InvalidateNetworkFromEvent()
    {
        long now = Environment.TickCount64;
        long previous = Interlocked.Exchange(ref _lastNetworkEventTick, now);
        if (previous != 0 && now - previous < 500) return;
        InvalidateNetwork();
    }

    public static void InvalidateNetwork(bool dropPersistent = true)
    {
        lock (NetworkCacheLock) { _networkCache = null; _networkCacheAt = default; }
        NativeSystemProbeService.InvalidateNetworkCache();
        NetworkDiagnosticsService.Invalidate();
        if (dropPersistent) PersistentHardwareCacheService.Remove("network-active");
    }

    public static void InvalidateStorage(
        bool dropPersistent = true,
        bool preserveStableDriverMetadata = false,
        bool invalidateTemperatures = true,
        bool invalidateTrim = false)
    {
        lock (StorageCacheLock) { _storageCache = null; _storageCacheAt = default; }
        NativeSystemProbeService.InvalidateStorageCache(preserveStableDriverMetadata, invalidateTemperatures, invalidateTrim);
        if (!dropPersistent) return;
        PersistentHardwareCacheService.Remove("storage-devices");
        PersistentHardwareCacheService.Remove("storage-devices-v2");
    }

    public static async Task<NetworkAdapterInsight?> GetActiveNetworkAsync(CancellationToken token = default, bool forceRefresh = false)
    {
        if (forceRefresh) InvalidateNetwork();
        lock (NetworkCacheLock)
            if (_networkCache != null && DateTime.UtcNow - _networkCacheAt < TimeSpan.FromMinutes(2)) return _networkCache;

        await NetworkLoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (NetworkCacheLock)
                if (!forceRefresh && _networkCache != null && DateTime.UtcNow - _networkCacheAt < TimeSpan.FromMinutes(2)) return _networkCache;

            token.ThrowIfCancellationRequested();
            if (!forceRefresh && PersistentHardwareCacheService.TryRead<NetworkAdapterInsight>("network-active", TimeSpan.FromHours(6), out var persisted) && persisted != null)
            {
                lock (NetworkCacheLock) { _networkCache = persisted; _networkCacheAt = DateTime.UtcNow; }
                return persisted;
            }
            var x = await NativeSystemProbeService.GetNetworkAsync(token).ConfigureAwait(false);
            if (x == null) return null;
            string recommendation = x.RssEnabled
                ? "RSS je aktivní. Recommended ponechá Interrupt Moderation, Flow Control i Packet Coalescing beze změny."
                : "RSS není aktivní; Recommended ho může bezpečně zapnout, pokud ho adaptér podporuje.";
            var result = new NetworkAdapterInsight(x.Name, x.Description, x.SpeedMbps, x.Mtu, x.RssEnabled,
                x.RssQueues, x.DriverProvider, x.DriverVersion, x.AdvancedSummary, recommendation);
            lock (NetworkCacheLock) { _networkCache = result; _networkCacheAt = DateTime.UtcNow; }
            PersistentHardwareCacheService.Write("network-active", result);
            return result;
        }
        finally { NetworkLoadGate.Release(); }
    }

    public static async Task<IReadOnlyList<StorageDeviceInsight>> GetStorageAsync(CancellationToken token = default, bool forceRefresh = false)
    {
        if (forceRefresh) InvalidateStorage(preserveStableDriverMetadata: true);
        lock (StorageCacheLock)
            if (_storageCache != null && DateTime.UtcNow - _storageCacheAt < TimeSpan.FromMinutes(2)) return _storageCache;

        await StorageLoadGate.WaitAsync(token).ConfigureAwait(false);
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

    public static async Task<IReadOnlyDictionary<string, StartupInsight>> GetStartupInsightsAsync(
        IReadOnlyList<StartupEntry> items, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string fingerprint = ComputeStartupInsightFingerprint(items, out var fileStamps, token);
        if (_startupInsightCache != null && fingerprint == _startupInsightFingerprint && DateTime.UtcNow - _startupInsightCacheAt < TimeSpan.FromMinutes(2))
        {
            RememberStartupInsightUiSnapshot(items, _startupInsightCache);
            return _startupInsightCache;
        }

        await StartupInsightLoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_startupInsightCache != null && fingerprint == _startupInsightFingerprint && DateTime.UtcNow - _startupInsightCacheAt < TimeSpan.FromMinutes(2))
            {
                RememberStartupInsightUiSnapshot(items, _startupInsightCache);
                return _startupInsightCache;
            }

            var persisted = TryReadStartupInsightSnapshot();
            if (persisted != null && string.Equals(persisted.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                _startupInsightCache = persisted.Items;
                _startupInsightFingerprint = fingerprint;
                _startupInsightCacheAt = DateTime.UtcNow;
                RememberStartupInsightUiSnapshot(items, persisted.Items);
                return persisted.Items;
            }

            // Reuse timestamp probes from the fingerprint: no second File.Exists
            // per startup path, no LINQ distinct arrays, no duplicate cert reads.
            var signature = new Dictionary<string, (string Status, string Signer)>(
                fileStamps.Count, StringComparer.OrdinalIgnoreCase);
            DateTime nowUtc = DateTime.UtcNow;
            foreach (var pair in fileStamps)
            {
                token.ThrowIfCancellationRequested();
                if (pair.Value == 0) continue; // missing target, as before
                signature[pair.Key] = GetCachedStartupSignature(pair.Key, pair.Value,
                    StartupSignatureCache, StartupSignatureReader, nowUtc);
            }
            var map = new Dictionary<string, StartupInsight>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                string hay = (item.Name + " " + item.Command + " " + item.Publisher).ToLowerInvariant();
                bool protectedItem = hay.Contains("securityhealth") || hay.Contains("windows defender") ||
                    hay.Contains("audio service") || hay.Contains("rtkaud") || hay.Contains("synaptics") || hay.Contains("touchpad");
                string impact = EstimateImpact(hay, item.Enabled);
                string status = "Unknown", signer = string.Empty;
                if (item.FilePath != null && signature.TryGetValue(item.FilePath, out var sig)) { status = sig.Status; signer = sig.Signer; }
                string recommendation = protectedItem ? "Ponechat" : impact == "High" ? "Zakázat" : impact == "Medium" ? "Volitelné" : "Ponechat";
                string reason = protectedItem ? "Systémová/driver položka — Optimizer ji nedoporučuje vypínat."
                    : impact == "High" ? "Vyšší dopad na přihlášení; pokud aplikaci nepotřebuješ hned po startu, je vhodný kandidát k vypnutí."
                    : impact == "Medium" ? "Střední dopad; ponech podle toho, zda aplikaci používáš po každém přihlášení." : "Nízký dopad; není důvod ji vypínat jen kvůli výkonu.";
                map[item.Id] = new StartupInsight(item.Id, impact, status, signer, protectedItem, recommendation, reason);
            }
            _startupInsightCache = map;
            _startupInsightFingerprint = fingerprint;
            _startupInsightCacheAt = DateTime.UtcNow;
            RememberStartupInsightUiSnapshot(items, map);
            WriteStartupInsightSnapshot(new StartupInsightCachePayload(fingerprint, map));
            return map;
        }
        finally { StartupInsightLoadGate.Release(); }
    }


    private static readonly string[] StartupHighImpactTokens =
        ["steam", "teams", "epic", "battle.net", "adobe", "onedrive", "launcher", "updater", "update.exe"];
    private static readonly string[] StartupMediumImpactTokens =
        ["spotify", "dropbox", "icloud", "java", "razer", "logitech", "corsair", "asus", "armoury"];


}
