using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AdvancedCenterService
{
    public static async Task<WindowsUpdateCenterStatus> GetWindowsUpdateStatusAsync(CancellationToken token = default)
    {
        Task<WindowsUpdateCenterStatus> task;
        lock (WindowsUpdateGate)
        {
            if (_windowsUpdateCache != null && DateTime.UtcNow - _windowsUpdateCacheAt < TimeSpan.FromSeconds(20))
                return _windowsUpdateCache;

            if (_windowsUpdateInFlight == null)
            {
                int generation = _windowsUpdateGeneration;
                var created = LoadWindowsUpdateStatusCoreAsync(generation);
                _windowsUpdateInFlight = created;
                task = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (WindowsUpdateGate)
                        if (ReferenceEquals(_windowsUpdateInFlight, created))
                            _windowsUpdateInFlight = null;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                task = _windowsUpdateInFlight;
            }
        }

        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<WindowsUpdateCenterStatus> LoadWindowsUpdateStatusCoreAsync(int generation)
    {
        var result = await Task.Run(NativeSystemProbeService.ReadWindowsUpdateStatus).ConfigureAwait(false);
        lock (WindowsUpdateGate)
        {
            if (generation == _windowsUpdateGeneration)
            {
                _windowsUpdateCache = result;
                _windowsUpdateCacheAt = DateTime.UtcNow;
            }
        }
        return result;
    }

    private static bool RegistryValueEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb);
        if (left is string[] ls && right is string[] rs) return ls.SequenceEqual(rs, StringComparer.Ordinal);
        return Equals(left, right);
    }

    public static async Task RepairWindowsUpdateAsync(CancellationToken token = default)
    {
        var dism = await PrivilegedProcessRunner.RunAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", TimeSpan.FromMinutes(25), token).ConfigureAwait(false);
        if (dism.ExitCode != 0) throw new InvalidOperationException("DISM RestoreHealth selhal: " + dism.StdErr);
        var sfc = await PrivilegedProcessRunner.RunAsync("sfc.exe", "/scannow", TimeSpan.FromMinutes(25), token).ConfigureAwait(false);
        if (sfc.ExitCode != 0 && sfc.ExitCode != 1) throw new InvalidOperationException("SFC selhal: " + sfc.StdErr);
    }

    public static async Task<IReadOnlyList<AppHealthCheck>> GetAppHealthAsync(CancellationToken token = default)
    {
        // Single read: the invalidator nulls the field outside any lock, so a
        // second read here could return null from a non-nullable Task result.
        IReadOnlyList<AppHealthCheck>? cachedHealth = _appHealthCache;
        if (cachedHealth != null && DateTime.UtcNow - _appHealthCacheAt < TimeSpan.FromSeconds(30)) return cachedHealth;
        var list = new List<AppHealthCheck>();
        string exe = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.exe");
        list.Add(new("Optimizer executable", File.Exists(exe), File.Exists(exe) ? exe : "Soubor chybí"));
        string resources = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.pri");
        string legacyResources = Path.Combine(AppContext.BaseDirectory, "resources.pri");
        bool resourcesOk = File.Exists(resources) || File.Exists(legacyResources);
        list.Add(new("WinUI resources", resourcesOk, resourcesOk ? (File.Exists(resources) ? "SpankyhoOptimizer.pri OK" : "resources.pri OK") : "WinUI PRI resource chybí"));
        list.Add(new(".NET runtime", Environment.Version.Major >= 10, Environment.Version.ToString()));
        list.Add(await GetWingetHealthAsync(token).ConfigureAwait(false));
        try
        {
            Directory.CreateDirectory(LogService.Root);
            string probe = Path.Combine(LogService.Root, ".health-probe");
            await File.WriteAllTextAsync(probe, "ok", token).ConfigureAwait(false);
            File.Delete(probe);
            list.Add(new("ProgramData write", true, LogService.Root));
        }
        catch (Exception ex) { list.Add(new("ProgramData write", false, ex.Message)); }
        var wu = await GetWindowsUpdateStatusAsync(token).ConfigureAwait(false);
        list.Add(new("Windows Update services", wu.Services.Contains("wuauserv=Running", StringComparison.OrdinalIgnoreCase), wu.Services));
        _appHealthCache = list;
        _appHealthCacheAt = DateTime.UtcNow;
        return list;
    }

    public static async Task<StorageAdvancedStatus> GetStorageAdvancedAsync(CancellationToken token = default)
    {
        if (_storageCache != null && DateTime.UtcNow - _storageCacheAt < TimeSpan.FromSeconds(30)) return _storageCache;
        Task<StorageAdvancedStatus> task;
        lock (StorageGate)
        {
            if (_storageCache != null && DateTime.UtcNow - _storageCacheAt < TimeSpan.FromSeconds(30)) return _storageCache;
            if (_storageInFlight == null)
            {
                var created = LoadStorageAdvancedCoreAsync();
                _storageInFlight = created;
                task = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (StorageGate)
                        if (ReferenceEquals(_storageInFlight, created))
                            _storageInFlight = null;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                task = _storageInFlight;
            }
        }
        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<StorageAdvancedStatus> LoadStorageAdvancedCoreAsync()
    {
        string volumes = string.Join(" • ", (RustNativeCore.TryGetFixedVolumeSnapshot() ?? Array.Empty<(string Name, ulong AvailableBytes, ulong TotalBytes)>())
            .Select(x => $"{x.Name.TrimEnd('\\')}: {x.AvailableBytes / 1073741824d:0.0} / {x.TotalBytes / 1073741824d:0.0} GB free/total"));
        var disks = await SystemInsightService.GetStorageAsync(CancellationToken.None).ConfigureAwait(false);
        string physical = string.Join(" • ", disks.Select(x =>
            $"{x.Name} | FW {x.Firmware} | {(x.TemperatureC.HasValue ? x.TemperatureC.Value.ToString("0") + " °C" : "teplota N/A")}"));
        var result = new StorageAdvancedStatus(string.IsNullOrWhiteSpace(volumes) ? "Nejsou data" : volumes, string.IsNullOrWhiteSpace(physical) ? "Nejsou data" : physical);
        lock (StorageGate)
        {
            _storageCache = result;
            _storageCacheAt = DateTime.UtcNow;
        }
        return result;
    }

    private static async Task<AppHealthCheck> GetWingetHealthAsync(CancellationToken token)
    {
        Task<AppHealthCheck> task;
        lock (WingetHealthGate)
        {
            // A failed winget probe must not be vouched for forever; successes
            // stay cached until an explicit invalidation.
            AppHealthCheck? winget = _wingetHealthCache;
            if (winget != null && (winget.Ok ||
                DateTime.UtcNow - _wingetHealthCacheAt < TimeSpan.FromSeconds(30))) return winget;
            if (_wingetHealthInFlight == null)
            {
                var created = ProbeWingetHealthAsync();
                _wingetHealthInFlight = created;
                task = created;
                _ = ObserveWingetHealthAsync(created);
            }
            else
            {
                task = _wingetHealthInFlight;
            }
        }
        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task ObserveWingetHealthAsync(Task<AppHealthCheck> created)
    {
        try
        {
            AppHealthCheck result = await created.ConfigureAwait(false);
            lock (WingetHealthGate)
            {
                _wingetHealthCache = result;
                _wingetHealthCacheAt = DateTime.UtcNow;
                if (ReferenceEquals(_wingetHealthInFlight, created))
                    _wingetHealthInFlight = null;
            }
        }
        catch
        {
            lock (WingetHealthGate)
                if (ReferenceEquals(_wingetHealthInFlight, created))
                    _wingetHealthInFlight = null;
        }
    }

    private static void InvalidateWindowsUpdateCaches()
    {
        lock (WindowsUpdateGate)
        {
            _windowsUpdateGeneration++;
            _windowsUpdateCache = null;
            _windowsUpdateCacheAt = default;
            _windowsUpdateInFlight = null;
        }

        _appHealthCache = null;
        _appHealthCacheAt = default;
    }

    private static async Task<AppHealthCheck> ProbeWingetHealthAsync()
    {
        try
        {
            string alias = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "winget.exe");

            if (File.Exists(alias))
            {
                string? version = null;
                try
                {
                    // One native read of the version resource; a file it cannot
                    // answer for still goes through the managed reader.
                    if (RustNativeCore.TryGetVersionInfo(alias, out var native))
                        version = native.ProductVersion ?? native.FileVersion;
                    else
                    {
                        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(alias);
                        version = info.ProductVersion ?? info.FileVersion;
                    }
                }
                catch { }

                string detail = string.IsNullOrWhiteSpace(version)
                    ? "Windows App Execution Alias je dostupný."
                    : $"Windows App Execution Alias • {version}";
                return new AppHealthCheck("Winget", true, detail);
            }

            var w = await ProcessRunner.RunAsync(
                "winget.exe", "--version", TimeSpan.FromSeconds(4), CancellationToken.None).ConfigureAwait(false);
            string detailText = string.IsNullOrWhiteSpace(w.StdOut) ? w.StdErr : w.StdOut;
            return new AppHealthCheck("Winget", w.ExitCode == 0, detailText.Trim());
        }
        catch (Exception ex) { return new AppHealthCheck("Winget", false, ex.Message); }
    }
}
