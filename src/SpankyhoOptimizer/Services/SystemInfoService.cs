using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record OverviewSnapshot(
    string Windows,
    string Cpu,
    string Gpu,
    string Ram,
    string RamHardware,
    string Motherboard,
    string Disk,
    string Network,
    string PowerPlan);

public static partial class SystemInfoService
{
    private static readonly char[] CleanTextSeparators = { ' ', '\t', '\r', '\n' };
    // .NET 10 specialized lock avoids Monitor overhead on the high-frequency snapshot cache path.
    private static readonly System.Threading.Lock CacheLock = new();
    private static readonly object HardwareIdentityLock = new();
    private static OverviewSnapshot? _cached;
    // Atomic cache publication: callers must never observe a completed task
    // paired with a different generation's timestamp. One object is published
    // through a single volatile pointer on the lock-free Overview hot path.
    private sealed record PublishedOverview(Task<OverviewSnapshot> Task, DateTime CapturedUtc);
    private static PublishedOverview? _published;
    private static HardwareIdentity? _hardwareIdentity;
    private static DateTime _cachedAt;
    private static Task<OverviewSnapshot>? _flight;
    private static int _generation;
    private static readonly object NetworkSummaryLock = new();
    private static string? _networkSummary;
    private static DateTime _networkSummaryAt;
    private static readonly TimeSpan NetworkSummaryTtl = TimeSpan.FromSeconds(10);

    internal sealed record HardwareIdentity(string Cpu, string Motherboard, string Ram);
    private sealed record RamModuleInfo(ulong Capacity, uint Speed, uint ConfiguredSpeed, ushort MemoryType, string Manufacturer, string PartNumber);
    private const string HardwareIdentityPersistentKey = "overview-hardware-identity-v1";
    private const string InstalledMemoryTotalSuffix = " GB (součet bez SMBIOS detailů modulů)";
    private static readonly TimeSpan HardwareIdentityPersistentTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromMinutes(2);

    // Reject future timestamps after a wall-clock rollback or resume.
    internal static bool IsSnapshotFresh(DateTime cachedAt, DateTime nowUtc, TimeSpan ttl) =>
        cachedAt != default && nowUtc >= cachedAt && nowUtc - cachedAt < ttl;

    public static OverviewSnapshot? TryGetFreshSnapshot()
    {
        lock (CacheLock)
            return _cached != null && IsSnapshotFresh(_cachedAt, DateTime.UtcNow, SnapshotTtl) ? _cached : null;
    }

    public static Task<OverviewSnapshot> GetSnapshotAsync(bool forceRefresh = false)
    {
        // Fast path: immutable completed snapshot task, published only after a successful build.
        // Invalidation clears this reference before rebuilding the next generation.
        if (!forceRefresh)
        {
            PublishedOverview? published = System.Threading.Volatile.Read(ref _published);
            if (published != null &&
                IsSnapshotFresh(published.CapturedUtc, DateTime.UtcNow, SnapshotTtl))
                return published.Task;
        }
        lock (CacheLock)
        {
            if (!forceRefresh && _cached != null && IsSnapshotFresh(_cachedAt, DateTime.UtcNow, SnapshotTtl))
            {
                if (_published != null) return _published.Task;
                // Only reachable for an older, still-valid locked snapshot.
                var published = new PublishedOverview(Task.FromResult(_cached), _cachedAt);
                System.Threading.Volatile.Write(ref _published, published);
                return published.Task;
            }
            if (!forceRefresh && _flight != null)
                return _flight;
            if (forceRefresh)
            {
                // Refresh only dynamic Overview data. CPU/baseboard/RAM identity is machine-stable
                // and is invalidated explicitly by HardwareSnapshotService.Invalidate() on hardware changes.
                // Clearing it here made every ordinary force refresh pay persistent JSON/WMI identity cost.
                _generation++;
                _cached = null;
                System.Threading.Volatile.Write(ref _published, null);
                _cachedAt = default;
            }

            int generation = _generation;
            var created = Task.Run(() =>
            {
                var snapshot = BuildSnapshot();
                lock (CacheLock)
                {
                    if (generation == _generation)
                    {
                        _cached = snapshot;
                        _cachedAt = DateTime.UtcNow;
                        var published = new PublishedOverview(Task.FromResult(snapshot), _cachedAt);
                        System.Threading.Volatile.Write(ref _published, published);
                    }
                }
                return snapshot;
            });
            _flight = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                lock (CacheLock)
                    if (ReferenceEquals(_flight, created)) _flight = null;
            }, System.Threading.CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return created;
        }
    }

    public static void InvalidateDynamic()
    {
        lock (CacheLock)
        {
            _generation++;
            _cached = null;
            System.Threading.Volatile.Write(ref _published, null);
            _cachedAt = default;
            _flight = null;
        }
    }

    public static void Invalidate()
    {
        lock (CacheLock)
        {
            _generation++;
            _cached = null;
            System.Threading.Volatile.Write(ref _published, null);
            _cachedAt = default;
            _flight = null;
        }

        lock (HardwareIdentityLock)
        {
            _hardwareIdentity = null;
            PersistentHardwareCacheService.Remove(HardwareIdentityPersistentKey);
        }
    }

    private static OverviewSnapshot BuildSnapshot()
    {
        var sw = Stopwatch.StartNew();
        long p0 = sw.ElapsedMilliseconds;
        string windows = GetWindows();
        long p1 = sw.ElapsedMilliseconds;
        HardwareIdentity identity = GetHardwareIdentity();
        long p2 = sw.ElapsedMilliseconds;
        string gpu = GetGpuNameFast();
        long p3 = sw.ElapsedMilliseconds;
        string ram = GetRam();
        long p4 = sw.ElapsedMilliseconds;
        string disk = GetDisk();
        long p5 = sw.ElapsedMilliseconds;
        string network = GetNetwork();
        long p6 = sw.ElapsedMilliseconds;
        string power = GetPowerPlan();
        long p7 = sw.ElapsedMilliseconds;
        return new OverviewSnapshot(windows, identity.Cpu, gpu, ram, identity.Ram, identity.Motherboard, disk, network, power);
    }
    private static string GetWindows()
    {
        try
        {
            var identity = RustNativeCore.TryGetSystemIdentity();
            if (identity is null) return "Windows neuvedeno";
            string product = identity.Value.Product;
            string buildText = identity.Value.Build;
            if (!int.TryParse(buildText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int build) || build <= 0) return "Windows neuvedeno";
            if (build >= 22000 && product.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                product = product.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
            else if (build >= 22000 && !product.Contains("Windows 11", StringComparison.OrdinalIgnoreCase))
                product = "Windows 11 " + product.Replace("Microsoft", string.Empty, StringComparison.OrdinalIgnoreCase).Replace("Windows", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            string display = identity.Value.Display;
            string ubr = identity.Value.Ubr;
            string fullBuild = string.IsNullOrWhiteSpace(ubr) ? buildText : buildText + "." + ubr;
            return string.IsNullOrWhiteSpace(display) ? $"{product} • build {fullBuild}" : $"{product} • {display} • build {fullBuild}";
        }
        catch { return "Windows neuvedeno"; }
    }


}
