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


    public static void InvalidateCache()

    {

        lock (CacheLock) { _cache = null; _cacheAt = default; }

        PersistentHardwareCacheService.Remove(PersistentCacheKey);

    }


    internal static async Task RunPersistentCacheSmokeAsync(CancellationToken token)

    {

        InvalidateCache();


        var freshSw = Stopwatch.StartNew();

        var fresh = await GetAsync().WaitAsync(token).ConfigureAwait(false);

        freshSw.Stop();


        lock (CacheLock)

        {

            _cache = null;

            _cacheAt = default;

            _flight = null;

        }


        var persistentSw = Stopwatch.StartNew();

        var persisted = await GetAsync().WaitAsync(token).ConfigureAwait(false);

        persistentSw.Stop();


        if (!fresh.SequenceEqual(persisted, StringComparer.OrdinalIgnoreCase))

            throw new InvalidOperationException("Ghost USB persistent cache mismatch.");

        if (persistentSw.ElapsedMilliseconds > 150)

            throw new InvalidOperationException($"Ghost USB persistent cache is too slow: {persistentSw.ElapsedMilliseconds} ms.");


        LogService.Info($"GHOST_USB_CACHE_SMOKE_OK freshMs={freshSw.ElapsedMilliseconds} persistentMs={persistentSw.ElapsedMilliseconds} count={persisted.Count}");

    }


    [GeneratedRegex(@"Instance ID:\s*(.+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]

    private static partial Regex PnpUtilInstanceIdRegex();


    private static async Task<bool> IsCurrentlyDisconnectedAsync(string instanceId)

    {

        // The removal guard must not depend on pnputil text at all when the

        // native set is readable; unfiltered matches the /disconnected query.

        IReadOnlyList<string>? native = RustNativeCore.TryGetDisconnectedDevices(null);

        if (native != null)

            return native.Any(id => string.Equals(id, instanceId, StringComparison.OrdinalIgnoreCase));

        var result = await ProcessRunner.RunAsync("pnputil.exe", "/enum-devices /disconnected", TimeSpan.FromSeconds(30));

        if (!result.Success) throw new InvalidOperationException("Fresh disconnected-device read-back selhal: " + (result.StdErr + result.StdOut).Trim());

        return PnpUtilInstanceIdRegex().Matches(result.StdOut)

            .Select(m => m.Groups[1].Value.Trim())

            .Any(id => string.Equals(id, instanceId, StringComparison.OrdinalIgnoreCase));

    }


    public static async Task RemoveAsync(string instanceId)

    {

        // The bus an id names decides what `pnputil /remove-device` may be

        // handed, so the core answers it; an id it cannot read whole is

        // measured by the managed pattern, which is the rule that stood here.

        bool namesRemovableBus = RustNativeCore.TryReadDeviceInstanceIdIsBusEnumeration(

                instanceId, out bool nativeBus)

            ? nativeBus

            : RemovableBusPrefixRegex().IsMatch(instanceId);

        if (!namesRemovableBus) throw new ArgumentException("Neplatné USB ID.");

        if (!await IsCurrentlyDisconnectedAsync(instanceId).ConfigureAwait(false))

            throw new InvalidOperationException("Zařízení už není odpojené; odebrání bylo bezpečně zrušeno.");


        var result = await PrivilegedProcessRunner.RunAsync("pnputil.exe", $"/remove-device \"{instanceId}\"", TimeSpan.FromSeconds(30));

        if (!result.Success) throw new InvalidOperationException(result.StdErr + result.StdOut);

        if (await IsCurrentlyDisconnectedAsync(instanceId).ConfigureAwait(false))

            throw new InvalidOperationException("Read-back stále vidí zařízení mezi odpojenými položkami.");

        InvalidateCache();

        LogService.Info("Removed verified disconnected USB device: " + instanceId);

    }

}


public static partial class LauncherCacheService

{

    public static IReadOnlyDictionary<string, string[]> Catalog { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)

    {

        ["Steam"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Steam", "htmlcache") },

        ["Battle.net"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net", "Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battle.net", "Cache") },

        ["Epic Games"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpicGamesLauncher", "Saved", "webcache*") },

        ["EA app"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Electronic Arts", "EA Desktop", "CEF", "Cache") },

        ["Ubisoft Connect"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ubisoft Game Launcher", "cache") },

        ["Riot Client"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riot Games", "Riot Client", "Cache") },

        ["GOG Galaxy"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "GOG Galaxy", "webcache") },

        ["Discord"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Code Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "GPUCache") }

    };


    public static Task<long> GetSizeAsync(IEnumerable<string> paths, CancellationToken token = default) => Task.Run(() =>

    {

        long total = 0;

        foreach (string path in Expand(paths))

        {

            token.ThrowIfCancellationRequested();

            total += DirectorySize(path, token);

        }

        return total;

    }, token);


    // Cache cleanup must never traverse a junction or symbolic link. A planted

    // or redirected link inside TEMP/a launcher cache would otherwise make the

    // recursive delete remove files outside the selected cache root.


    public sealed record CleanupResult(long BeforeBytes, long AfterBytes, int FailedFiles)

    {

        public long FreedBytes => Math.Max(0, BeforeBytes - AfterBytes);

        public bool FullyCleared => AfterBytes == 0 && FailedFiles == 0;

    }


    public static Task<CleanupResult> ClearVerifiedAsync(IEnumerable<string> paths, CancellationToken token = default) => Task.Run(() =>

    {

        token.ThrowIfCancellationRequested();

        var expanded = Expand(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        long before = 0;

        foreach (string path in expanded)

        {

            token.ThrowIfCancellationRequested();

            before += DirectorySize(path, token);

        }


        int failed = 0;

        foreach (var path in expanded)

        {

            token.ThrowIfCancellationRequested();

            if (!Directory.Exists(path)) continue;

            // A redirected cache root is refused, not followed. Report it as a

            // failure so the UI never claims a junctioned tree was cleared.

            if (IsReparsePoint(path)) { failed++; continue; }

            var (files, dirs) = EnumerateTreeNoReparse(path, token);


            foreach (var file in files)

            {

                token.ThrowIfCancellationRequested();

                try { File.Delete(file); } catch { failed++; }

            }


            foreach (var dir in dirs.OrderByDescending(x => x.Length))

            {

                token.ThrowIfCancellationRequested();

                try { Directory.Delete(dir, false); } catch { if (Directory.Exists(dir)) failed++; }

            }

        }


        long after = 0;

        foreach (string path in expanded)

        {

            token.ThrowIfCancellationRequested();

            after += DirectorySize(path, token);

        }

        return new CleanupResult(before, after, failed);

    }, token);


}


public static class LauncherGamingModeService

{

    private static readonly Dictionary<string, string[]> Processes = new(StringComparer.OrdinalIgnoreCase)

    {

        ["Steam"] = new[] { "steamwebhelper" },

        ["Battle.net"] = new[] { "Battle.net", "Agent" },

        ["Epic Games"] = new[] { "EpicWebHelper" },

        ["EA app"] = new[] { "EADesktop", "EABackgroundService" },

        ["Ubisoft Connect"] = new[] { "upc", "UbisoftConnect", "UplayWebCore" },

        ["Riot Client"] = new[] { "RiotClientServices", "RiotClientUxRender" },

        ["GOG Galaxy"] = new[] { "GalaxyClient Helper", "GalaxyClientService" },

        ["Discord"] = new[] { "Discord" }

    };


    public static Task<string> ApplyAsync(IEnumerable<string> selected) => Task.Run(() =>

    {

        var changed = new List<string>();

        var wanted = LauncherProcessMatcher.BuildIndex(selected, Processes);

        if (wanted.Count > 0)

        {

            // A single native snapshot replaces repeated full-table searches

            // for every selected launcher. Dispose *all* Process wrappers even

            // when an individual process cannot be inspected or modified.

            ProcessSnapshotCleanup.Inspect(Process.GetProcesses, processes =>

            {

                foreach (Process process in processes)

                {

                    try

                    {

                        string name = process.ProcessName;

                        if (!wanted.TryGetValue(name, out List<string>? launchers)) continue;

                        process.PriorityClass = ProcessPriorityClass.BelowNormal;

                        foreach (string launcher in launchers)

                            changed.Add($"{launcher}: {name}");

                    }

                    catch { /* Protected or already exited process. */ }

                }

                return true;

            });

        }

        LogService.Info("Launcher gaming mode: " + string.Join(", ", changed));

        return changed.Count == 0 ? "Neběží žádný vybraný pomocný proces." : "Priorita BelowNormal nastavena:\n" + string.Join("\n", changed.Distinct());

    });


    public static async Task<string> SetStartupAsync(IEnumerable<string> selected, bool enabled)

    {

        var wanted = selected.ToArray();

        var entries = await StartupManagerService.GetAsync();

        var changed = new List<string>();

        foreach (var entry in entries)

        {

            if (entry.Enabled == enabled) continue;

            var launcher = wanted.FirstOrDefault(x =>

                Processes.TryGetValue(x, out var names) &&

                LauncherProcessMatcher.StartupMatches(x, names, entry.Name, entry.Command));

            if (launcher == null) continue;

            await StartupManagerService.SetEnabledAsync(entry, enabled); changed.Add(entry.Name);

        }

        return changed.Count == 0 ? "Nebyla nalezena odpovídající položka po spuštění." : $"{(enabled ? "Obnoveno" : "Vypnuto")}:\n" + string.Join("\n", changed.Distinct());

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

