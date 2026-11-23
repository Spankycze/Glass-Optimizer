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
        // The scan stays in this process: a worker inherits our token, so a child
        // would add a process launch without adding any privilege, and the same
        // SetupAPI walk already answers the GPU and disk probes here. The 45 s
        // budget is enforced cooperatively — the native loop reads the cancel
        // flag once per device and reports no verdict when it stops.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        IReadOnlyList<DriverInventoryItem> result =
            await Task.Run(() => Scan(budget.Token), budget.Token).ConfigureAwait(false);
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
        var native = RustNativeCore.TryGetDriverInventory(token);
        if (native is null)
        {
            // A walk stopped by the budget also answers with no inventory; only
            // a kernel that cannot answer at all is a missing NativeCore.
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("NativeCore driver inventory is unavailable.");
        }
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
                item.Category, item.Manufacturer,
                string.IsNullOrWhiteSpace(item.Provider) ? item.Manufacturer : item.Provider,
                string.IsNullOrWhiteSpace(item.Version) ? "Unknown" : item.Version,
                date, item.InfName, item.Signed, item.ErrorCode));
        }
        return result.OrderBy(x => x.Category)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static async Task<ProcessResult> ExportAsync(string infName, string destination, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(infName)) throw new InvalidOperationException("Zařízení nemá dostupný INF název.");
        return await PrivilegedProcessRunner.RunAsync("pnputil.exe", $"/export-driver \"{infName}\" \"{destination}\"", TimeSpan.FromMinutes(2), token);
    }
}
