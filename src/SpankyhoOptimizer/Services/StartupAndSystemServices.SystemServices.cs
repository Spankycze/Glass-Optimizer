using System;

using System.Collections.Generic;

using System.Diagnostics;

using System.IO;

using System.Linq;

using System.Globalization;

using System.Text.RegularExpressions;

using System.Threading;

using System.Threading.Tasks;

using Microsoft.Win32;


namespace SpankyhoOptimizer.Services;


public sealed record StartupEntry(

    string Id, string Name, string Command, RegistryHive Hive, string RunPath, bool Enabled,

    string Publisher, string? FilePath, string SourceKind = "Registry", string? SourceId = null, bool CanToggle = true,

    RegistryView View = RegistryView.Registry64);


public sealed record StartupInventoryDelta(int Added, int Removed, int Changed)

{

    public bool HasChanges => Added > 0 || Removed > 0 || Changed > 0;

    public string Summary => HasChanges

        ? $"+{Added} / -{Removed} / ~{Changed}"

        : "Bez změn";

}

public static partial class GhostUsbService

{

    [GeneratedRegex("^(?:USB|HID)\\\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]

    private static partial Regex RemovableBusPrefixRegex();

    private const string PersistentCacheKey = "ghost-usb-v1";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(3);

    private static readonly object CacheLock = new();

    private static IReadOnlyList<string>? _cache;

    private static DateTime _cacheAt;

    private static Task<IReadOnlyList<string>>? _flight;

    public static IReadOnlyList<string>? TryGetFreshSnapshot()

    {

        lock (CacheLock)

        {

            if (_cache != null && DateTime.UtcNow - _cacheAt < CacheTtl)

                return _cache;

        }


        if (PersistentHardwareCacheService.TryReadMachineStable<string[]>(

                PersistentCacheKey, CacheTtl, out var persisted) &&

            persisted != null)

        {

            lock (CacheLock)

            {

                _cache = persisted;

                _cacheAt = DateTime.UtcNow;

            }

            LogService.Info("performance", $"GHOST_USB_PERSISTENT_HIT count={persisted.Length}");

            return persisted;

        }


        return null;

    }

    public static Task<IReadOnlyList<string>> GetAsync()

    {

        var cached = TryGetFreshSnapshot();

        if (cached != null) return Task.FromResult(cached);


        lock (CacheLock)

        {

            if (_cache != null && DateTime.UtcNow - _cacheAt < CacheTtl) return Task.FromResult(_cache);

            if (_flight != null && !_flight.IsCompleted) return _flight;

            _flight = LoadAsync();

            return _flight;

        }

    }

    private static async Task<IReadOnlyList<string>> LoadAsync()

    {

        try

        {

            IReadOnlyList<string>? native = RustNativeCore.TryGetDisconnectedDevices("USB");

            IReadOnlyList<string> data = native ?? await ReadDisconnectedUsbFallbackAsync().ConfigureAwait(false);

            PersistentHardwareCacheService.WriteMachineStable(PersistentCacheKey, data.ToArray());

            lock (CacheLock) { _cache = data; _cacheAt = DateTime.UtcNow; _flight = null; }

            return data;

        }

        catch { lock (CacheLock) _flight = null; throw; }

    }

    // Fallback for a device without a native verdict. The command already

    // restricts the class, and the instance path needs an escaped backslash

    // before the character class: a single one escapes the bracket itself, so

    // the previous pattern silently matched nothing.

    [GeneratedRegex(@"(?:USB|HID)\\[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]

    private static partial Regex DisconnectedUsbInstanceRegex();

    private static async Task<IReadOnlyList<string>> ReadDisconnectedUsbFallbackAsync()

    {

        var result = await ProcessRunner.RunAsync("pnputil.exe", "/enum-devices /disconnected /class USB", TimeSpan.FromSeconds(30));

        if (!result.Success) return Array.Empty<string>();

        return DisconnectedUsbInstanceRegex().Matches(result.StdOut)

            .Select(x => x.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    }
}

public static partial class StorageMaintenanceService

{

    private static readonly object HealthGate = new();

    private static string? _healthCache;

    private static DateTime _healthCacheAt;

    private static Task<string>? _healthInFlight;


    private static string DriveFallback() => string.Join("\n", DriveInfo.GetDrives().Where(x => x.IsReady)

        .Select(x => $"{x.Name} — {x.DriveFormat} — {x.AvailableFreeSpace / 1073741824d:0.0} GB volných"));


    public sealed record CleanupCategoryScan(string Id, string Name, IReadOnlyList<string> Paths, long Bytes);

    public sealed record CleanupScanResult(IReadOnlyList<CleanupCategoryScan> Categories, long TotalBytes);


}
