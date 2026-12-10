using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class ServiceCatalogService
{
    private static readonly object CacheLock = new();
    private static IReadOnlyList<ServiceInfo>? _cache;
    private static DateTime _cacheAt;
    private static Task<IReadOnlyList<ServiceInfo>>? _flight;
    private static readonly SemaphoreSlim ScanGate = new(1, 1);
    private static int _generation;

    private static readonly string[] RecommendedTargetNames =
        ["CscService", "DiagTrack", "MapsBroker", "StorSvc"];

    // Four displayed labels do not justify materializing the full service catalog.
    internal static Dictionary<string, int> ReadRecommendedStartTypes()
    {
        var found = new Dictionary<string, int>(RecommendedTargetNames.Length, StringComparer.OrdinalIgnoreCase);
        foreach (string name in RecommendedTargetNames)
        {
            if (!RustNativeCore.TryQueryServiceConfig(name, out uint type, out uint startType, out int error))
            {
                if (error == 1060) continue;
                return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }
            if ((type & 0x10) != 0 || (type & 0x20) != 0)
                found[name] = checked((int)startType);
        }
        return found;
    }

    // Same-process read-only A/B against the full registry catalog.
    internal static Task RunRecommendedStartModesSmokeAsync()
    {
        const int runs = 5;
        _ = ScanManaged(CancellationToken.None);
        if (ReadNativeCatalog() == null)
            throw new InvalidOperationException("Native service catalog is unavailable.");

        RunRecommendedStartModesMeasurementsPhase(runs);
        return Task.CompletedTask;
    }

    public static IReadOnlyList<ServiceInfo>? TryGetFreshSnapshot()
    {
        lock (CacheLock) return _cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(5) ? _cache : null;
    }

    public async Task<IReadOnlyList<ServiceInfo>> GetAsync(bool forceRefresh = false, CancellationToken token = default)
    {
        Task<IReadOnlyList<ServiceInfo>> work;
        lock (CacheLock)
        {
            if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(5)) return _cache;
            if (_flight != null && !_flight.IsCompleted)
            {
                work = _flight;
            }
            else
            {
                if (forceRefresh) _generation++;
                int generation = _generation;
                var created = ScanAsync(generation);
                _flight = work = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (CacheLock)
                        if (ReferenceEquals(_flight, created))
                            _flight = null;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        return await work.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ServiceInfo>> ScanAsync(int generation)
    {
        await ScanGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Scan(CancellationToken.None, generation)).ConfigureAwait(false);
        }
        finally
        {
            ScanGate.Release();
        }
    }
    private static IReadOnlyList<ServiceInfo> Scan(CancellationToken token, int generation)
    {
        token.ThrowIfCancellationRequested();
        if (ReadNativeCatalog() is { } native)
        {
            PublishCache(native, generation);
            return native;
        }

        ServiceInfo[]? result = ScanManaged(token);
        if (result == null) return Array.Empty<ServiceInfo>();
        PublishCache(result, generation);
        return result;
    }

    private static ServiceInfo[]? ReadNativeCatalog()
    {
        if (!RustNativeCore.TryReadServiceCatalog(out ServiceInfo[] rows)) return null;
        Array.Sort(rows, static (a, b) =>
            StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return rows;
    }

    private static ServiceInfo[]? ScanManaged(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var list = new List<ServiceInfo>(512);
        using RegistryKey? root = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services");
        if (root == null) return null;
        foreach (string name in root.GetSubKeyNames())
        {
            token.ThrowIfCancellationRequested();
            using RegistryKey? key = root.OpenSubKey(name);
            if (key == null) continue;
            // Service subkeys are writable by installers, so Type/Start can be
            // REG_BINARY or REG_MULTI_SZ. A conversion exception here escaped the
            // whole fallback catalog and left the Services page empty; an entry
            // whose Type cannot be read is not classifiable and drops alone, and
            // an unreadable Start keeps the Windows default (3 = manual).
            int? type = RustNativeCore.TryCoerceDword(key.GetValue("Type", 0));
            if (type is null || (type.Value & 0x10) == 0 && (type.Value & 0x20) == 0) continue;
            int startType = RustNativeCore.TryCoerceDword(key.GetValue("Start", 3)) ?? 3;
            string displayName = key.GetValue("DisplayName")?.ToString() ?? name;
            string imagePath = key.GetValue("ImagePath")?.ToString() ?? string.Empty;
            list.Add(new ServiceInfo(name, displayName, startType, imagePath));
        }
        list.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return list.ToArray();
    }

    private static void PublishCache(IReadOnlyList<ServiceInfo> result, int generation)
    {
        lock (CacheLock)
        {
            if (generation == _generation)
            {
                _cache = result;
                _cacheAt = DateTime.UtcNow;
            }
        }
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _generation++;
            _cache = null;
            _cacheAt = default;
            _flight = null;
        }
    }
}
