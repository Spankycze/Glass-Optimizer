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

public static partial class StorageMaintenanceService
{
    public static async Task<string> GetHealthAsync()
    {
        Task<string> task;
        lock (HealthGate)
        {
            if (_healthCache != null && DateTime.UtcNow - _healthCacheAt < TimeSpan.FromMinutes(15)) return _healthCache;
            if (_healthInFlight == null)
            {
                var created = LoadHealthCoreAsync();
                _healthInFlight = created;
                task = created;
                _ = ObserveHealthAsync(created);
            }
            else
            {
                task = _healthInFlight;
            }
        }

        // Cancelling the losing timer releases it at once instead of holding an
        // 800 ms timer for every health read that answers sooner.
        using var deadline = new CancellationTokenSource();
        var completed = await Task.WhenAny(task, Task.Delay(800, deadline.Token)).ConfigureAwait(false);
        deadline.Cancel();
        if (ReferenceEquals(completed, task)) return await task.ConfigureAwait(false);
        return DriveFallback();
    }

    private static async Task ObserveHealthAsync(Task<string> created)
    {
        try
        {
            string result = await created.ConfigureAwait(false);
            lock (HealthGate)
            {
                _healthCache = result;
                _healthCacheAt = DateTime.UtcNow;
                if (ReferenceEquals(_healthInFlight, created)) _healthInFlight = null;
            }
        }
        catch
        {
            lock (HealthGate)
                if (ReferenceEquals(_healthInFlight, created)) _healthInFlight = null;
        }
    }

    private static Task<string> LoadHealthCoreAsync()
    {
        // wmic.exe is absent on current Windows 11 builds. The physical-disk
        // inventory already comes from NativeCore, so the health text reads the
        // same rows as the storage page (14ms measured) instead of issuing a
        // second, managed WMI query (120ms measured).
        return Task.Run(() =>
        {
            try
            {
                var disks = RustNativeCore.TryGetPhysicalDiskSnapshot();
                if (disks is null) return DriveFallback();
                var blocks = new List<string>(disks.Count);
                foreach (var disk in disks)
                {
                    string model = string.IsNullOrWhiteSpace(disk.Model) ? "Neznámý" : disk.Model.Trim();
                    string status = string.IsNullOrWhiteSpace(disk.Status) ? "Unknown" : disk.Status.Trim();
                    string size = disk.SizeBytes.ToString(CultureInfo.InvariantCulture);
                    blocks.Add($"Model={model}{Environment.NewLine}Status={status}{Environment.NewLine}Size={size}");
                }
                return string.Join(Environment.NewLine + Environment.NewLine, blocks);
            }
            catch
            {
                return DriveFallback();
            }
        });
    }

    private static (string Id, string Name, string[] Paths)[] CleanupCategories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[]
        {
            ("temp", "Uživatelský Temp", new[] { Path.GetTempPath() }),
            ("d3d", "Direct3D shader cache", new[] { Path.Combine(local, "D3DSCache") }),
            ("nvidia", "NVIDIA shader cache", new[] { Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache") }),
            ("amd", "AMD shader cache", new[] { Path.Combine(local, "AMD", "DxCache") })
        };
    }

    public static async Task<CleanupScanResult> ScanSafeCleanupAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var definitions = CleanupCategories();
        var tasks = new Task<long>[definitions.Length];
        for (int i = 0; i < definitions.Length; i++)
            tasks[i] = LauncherCacheService.GetSizeAsync(definitions[i].Paths, token);

        await Task.WhenAll(tasks).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        var categories = new CleanupCategoryScan[definitions.Length];
        long total = 0;
        for (int i = 0; i < definitions.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            long bytes = await tasks[i].ConfigureAwait(false);
            categories[i] = new CleanupCategoryScan(definitions[i].Id, definitions[i].Name, definitions[i].Paths, bytes);
            total += bytes;
        }
        return new CleanupScanResult(categories, total);
    }

    public static async Task<long> GetSafeCleanupSizeAsync(CancellationToken token = default) =>
        (await ScanSafeCleanupAsync(token).ConfigureAwait(false)).TotalBytes;

    public static Task<LauncherCacheService.CleanupResult> ClearSafeCachesAsync(CancellationToken token = default) =>
        LauncherCacheService.ClearVerifiedAsync(SafeCleanupPaths(), token);

    public static Task<LauncherCacheService.CleanupResult> ClearSafeCachesAsync(IEnumerable<string> categoryIds, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var selected = categoryIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = CleanupCategories()
            .Where(x => selected.Contains(x.Id))
            .SelectMany(x => x.Paths)
            .ToArray();
        return LauncherCacheService.ClearVerifiedAsync(paths, token);
    }

    public static Task<long> GetShaderCacheSizeAsync(CancellationToken token = default) => LauncherCacheService.GetSizeAsync(ShaderCachePaths(), token);

    public static Task<LauncherCacheService.CleanupResult> ClearShaderCachesAsync(CancellationToken token = default) => LauncherCacheService.ClearVerifiedAsync(ShaderCachePaths(), token);

    private static IEnumerable<string> SafeCleanupPaths()
    {
        foreach (var category in CleanupCategories())
            foreach (string path in category.Paths)
                yield return path;
    }

    private static IEnumerable<string> ShaderCachePaths()
    {
        foreach (var category in CleanupCategories())
        {
            if (category.Id.Equals("temp", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string path in category.Paths)
                yield return path;
        }
    }
}
