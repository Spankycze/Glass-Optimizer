using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record DriverInventoryItem(string DeviceId, string Name, string DeviceClass, string Category,
    string Manufacturer, string Provider, string Version, DateTime? Date, string InfName, bool Signed, int ErrorCode);

public static class DriverInventoryService
{
    private static readonly object CacheLock = new();
    private static IReadOnlyList<DriverInventoryItem>? _cache;
    private static DateTime _cacheAt;
    private static Task<IReadOnlyList<DriverInventoryItem>>? _flight;
    private static int _cacheGeneration;
    private static int _flightGeneration = -1;

    public static async Task<IReadOnlyList<DriverInventoryItem>> GetAsync(bool force = false, CancellationToken token = default)
    {
        Task<IReadOnlyList<DriverInventoryItem>> work;
        lock (CacheLock)
        {
            if (!force && _cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(3))
                return _cache;
            if (_flight != null && !_flight.IsCompleted && _flightGeneration == _cacheGeneration)
            {
                work = _flight;
            }
            else
            {
                int generation = _cacheGeneration;
                _flightGeneration = generation;
                var created = LoadFreshAsync(generation);
                _flight = work = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (CacheLock)
                        if (ReferenceEquals(_flight, created))
                        {
                            _flight = null;
                            _flightGeneration = -1;
                        }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        return await work.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<DriverInventoryItem>> LoadFreshAsync(int generation)
    {
        IReadOnlyList<DriverInventoryItem> result = !WorkerExecutionContext.IsWorker
            ? await WorkerClientService.RunAsync<DriverInventoryItem[]>("drivers", null, TimeSpan.FromSeconds(45), CancellationToken.None).ConfigureAwait(false)
            : await Task.Run(() => Scan(CancellationToken.None)).ConfigureAwait(false);
        lock (CacheLock)
        {
            if (generation == _cacheGeneration)
            {
                _cache = result;
                _cacheAt = DateTime.UtcNow;
            }
            else
            {
                LogService.Info("drivers", $"DRIVER_INVENTORY_STALE_RESULT_DROPPED generation={generation} current={_cacheGeneration}");
            }
        }
        return result;
    }

    public static void Invalidate()
    {
        lock (CacheLock)
        {
            _cacheGeneration++;
            _cache = null;
            _cacheAt = default;
            _flight = null;
            _flightGeneration = -1;
        }
    }
    private static DriverInventoryItem[] Scan(CancellationToken token)
    {
        var native = RustNativeCore.TryGetDriverInventory(token)
            ?? throw new InvalidOperationException("NativeCore driver inventory is unavailable.");
        var result = new List<DriverInventoryItem>(native.Count);
        foreach (var item in native)
        {
            token.ThrowIfCancellationRequested();
            DateTime? date = null;
            if (item.DateFileTime > 0)
            {
                try { date = DateTime.FromFileTimeUtc(item.DateFileTime).ToLocalTime(); }
                catch (ArgumentOutOfRangeException) { }
            }
            result.Add(new DriverInventoryItem(item.DeviceId, item.Name, item.DeviceClass,
                Classify(item.DeviceClass, item.Name), item.Manufacturer,
                string.IsNullOrWhiteSpace(item.Provider) ? item.Manufacturer : item.Provider,
                string.IsNullOrWhiteSpace(item.Version) ? "Unknown" : item.Version,
                date, item.InfName, item.Signed, item.ErrorCode));
        }
        return result.OrderBy(x => x.Category)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string Classify(string cls, string name)
    {
        string x = cls + " " + name;
        if (x.Contains("DISPLAY", StringComparison.OrdinalIgnoreCase)) return "GPU";
        if (x.Contains("NET", StringComparison.OrdinalIgnoreCase)) return "Network";
        if (x.Contains("MEDIA", StringComparison.OrdinalIgnoreCase) || x.Contains("AUDIO", StringComparison.OrdinalIgnoreCase)) return "Audio";
        if (x.Contains("USB", StringComparison.OrdinalIgnoreCase) || x.Contains("HID", StringComparison.OrdinalIgnoreCase)) return "USB / HID";
        if (x.Contains("SCSI", StringComparison.OrdinalIgnoreCase) || x.Contains("STORAGE", StringComparison.OrdinalIgnoreCase) || x.Contains("DISK", StringComparison.OrdinalIgnoreCase)) return "Storage";
        if (x.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase) || x.Contains("PCI", StringComparison.OrdinalIgnoreCase)) return "Chipset / System";
        return "Other";
    }

    public static async Task<ProcessResult> ExportAsync(string infName, string destination, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(infName)) throw new InvalidOperationException("Zařízení nemá dostupný INF název.");
        return await PrivilegedProcessRunner.RunAsync("pnputil.exe", $"/export-driver \"{infName}\" \"{destination}\"", TimeSpan.FromMinutes(2), token);
    }
}
