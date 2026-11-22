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

public static class SystemInfoService
{
    private static readonly char[] CleanTextSeparators = { ' ', '\t', '\r', '\n' };
    // Native kernel32 physical-memory counters shared by Overview and Memory
    // Tweaks. Avoid a separate Win32_OperatingSystem WMI query for a value the
    // kernel supplies synchronously without WMI provider startup/COM traffic.
    internal static bool TryReadPhysicalMemory(out double totalGb, out double availableGb)
    {
        totalGb = availableGb = 0;
        if (RustNativeCore.TryReadPhysicalMemory(out ulong nativeTotal, out ulong nativeAvailable) &&
            nativeTotal > 0)
        {
            totalGb = nativeTotal / 1073741824d;
            availableGb = Math.Min(nativeAvailable, nativeTotal) / 1073741824d;
            return true;
        }
        return false;
    }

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
        LogService.Info("performance", $"OVERVIEW_SNAPSHOT_PHASE windowsMs={p1-p0} identityMs={p2-p1} gpuMs={p3-p2} ramMs={p4-p3} diskMs={p5-p4} networkMs={p6-p5} powerMs={p7-p6} totalMs={p7}");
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
            if (!int.TryParse(buildText, out int build) || build <= 0) return "Windows neuvedeno";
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

    private static HardwareIdentity GetHardwareIdentity()
    {
        lock (HardwareIdentityLock)
        {
            if (_hardwareIdentity != null) return _hardwareIdentity;

            var persistedSw = Stopwatch.StartNew();
            if (PersistentHardwareCacheService.TryReadMachineStable<HardwareIdentity>(
                    HardwareIdentityPersistentKey, HardwareIdentityPersistentTtl, out var persisted) &&
                persisted != null && IsCompleteIdentity(persisted))
            {
                _hardwareIdentity = persisted;
                LogService.Info("performance", $"HARDWARE_IDENTITY_PERSISTENT_HIT ms={persistedSw.ElapsedMilliseconds}");
                return _hardwareIdentity;
            }

            var built = BuildHardwareIdentity();
            // A transient SMBIOS read failure must not be frozen into the 30-day machine-stable cache.
            if (IsCompleteIdentity(built))
                PersistentHardwareCacheService.WriteMachineStable(HardwareIdentityPersistentKey, built);
            _hardwareIdentity = built;
            return _hardwareIdentity;
        }
    }

    private static HardwareIdentity BuildHardwareIdentity()
    {
        string cpu = GetCpu();
        string motherboard = "Základní deska neuvedena";
        string ramHardware = "RAM hardware neuveden";

        var inventory = RustNativeCore.TryGetSmbiosMemoryInventory();
        if (inventory is null)
        {
            LogService.Error("hardware", "Native SMBIOS hardware identity snapshot unavailable");
        }
        else
        {
            var modules = new List<RamModuleInfo>();
            ulong installedTotalBytes = 0;
            foreach (var (kind, fields) in inventory)
            {
                if (kind == "T")
                {
                    // Fallback row from GetPhysicallyInstalledSystemMemory: total only,
                    // because this device exposes no SMBIOS type-17 records.
                    _ = ulong.TryParse(fields[0], out installedTotalBytes);
                }
                else if (kind == "B")
                {
                    string candidate = FormatMotherboard(fields[0], fields[1]);
                    if (!candidate.Equals("Základní deska neuvedena", StringComparison.Ordinal)) motherboard = candidate;
                }
                else if (ulong.TryParse(fields[0], out ulong capacity) &&
                         uint.TryParse(fields[1], out uint speed) &&
                         uint.TryParse(fields[2], out uint configured) &&
                         ushort.TryParse(fields[3], out ushort memoryType))
                {
                    modules.Add(new RamModuleInfo(capacity, speed, configured, memoryType,
                        CleanText(fields[4]), CleanText(fields[5])));
                }
            }
            if (modules.Count > 0) ramHardware = FormatRamHardware(modules);
            else if (installedTotalBytes >= 1024UL * 1024 * 1024)
                ramHardware = $"{installedTotalBytes / (1024UL * 1024 * 1024)}{InstalledMemoryTotalSuffix}";
        }

        LogService.Info("hardware", $"HARDWARE_IDENTITY cpu={cpu} board={motherboard} ram={ramHardware}");
        return new HardwareIdentity(cpu, motherboard, ramHardware);
    }

    private static bool IsCompleteIdentity(HardwareIdentity identity) =>
        !identity.Cpu.Equals("CPU neuvedeno", StringComparison.Ordinal) &&
        !identity.Motherboard.Equals("Základní deska neuvedena", StringComparison.Ordinal) &&
        !identity.Ram.Equals("RAM hardware neuveden", StringComparison.Ordinal) &&
        !identity.Ram.EndsWith(InstalledMemoryTotalSuffix, StringComparison.Ordinal);

    private static string GetCpu()
    {
        try
        {
            var identity = RustNativeCore.TryGetSystemIdentity();
            string value = CleanText(identity?.Cpu);
            return string.IsNullOrWhiteSpace(value) ? "CPU neuvedeno" : value;
        }
        catch { return "CPU neuvedeno"; }
    }

    private static string FormatMotherboard(string? manufacturer, string? product)
    {
        string maker = CleanText(manufacturer);
        string model = CleanText(product);
        if (IsPlaceholder(maker)) maker = string.Empty;
        if (IsPlaceholder(model)) model = string.Empty;
        if (maker.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase)) maker = "GIGABYTE";
        else if (maker.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase)) maker = "ASUS";
        else if (maker.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase)) maker = "MSI";
        else if (maker.Contains("ASRock", StringComparison.OrdinalIgnoreCase)) maker = "ASRock";

        if (!string.IsNullOrWhiteSpace(maker) && model.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
            maker = string.Empty;
        string result = CleanText(maker + " " + model);
        return string.IsNullOrWhiteSpace(result) ? "Základní deska neuvedena" : result;
    }

    private static string FormatRamHardware(IReadOnlyList<RamModuleInfo> modules)
    {
        double totalGb = modules.Sum(x => (double)x.Capacity) / 1073741824d;
        uint clock = modules.Select(x => x.ConfiguredSpeed > 0 ? x.ConfiguredSpeed : x.Speed)
            .Where(x => x > 0).GroupBy(x => x).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Key)
            .Select(x => x.Key).FirstOrDefault();
        ushort memoryType = modules.Where(x => x.MemoryType > 0).GroupBy(x => x.MemoryType)
            .OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault();
        string type = MemoryTypeName(memoryType);

        string[] parts = modules.Select(x => CleanText(x.PartNumber)).Where(x => !IsPlaceholder(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string part = parts.Length == 1 ? parts[0] : string.Join(" / ", parts.Take(2));

        string[] vendors = modules.Select(x => NormalizeMemoryVendor(x.Manufacturer, x.PartNumber))
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string vendor = vendors.Length == 1 ? vendors[0] : string.Join(" / ", vendors.Take(2));

        string speedText = clock > 0 ? (type == "RAM" ? $"{clock} MHz" : $"{type}-{clock}") : type;
        string identity = CleanText(vendor + " " + part);
        string moduleText = string.Empty;
        if (modules.Count > 1 && modules.All(x => x.Capacity == modules[0].Capacity))
            moduleText = $"{modules.Count}×{modules[0].Capacity / 1073741824d:0.#} GB";

        var pieces = new[] { $"{totalGb:0.#} GB {speedText}", identity, moduleText }
            .Where(x => !string.IsNullOrWhiteSpace(x));
        return string.Join(" • ", pieces);
    }

    private static string NormalizeMemoryVendor(string manufacturer, string partNumber)
    {
        string maker = CleanText(manufacturer);
        string part = CleanText(partNumber);
        if (!IsPlaceholder(maker) && !maker.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return maker;
        if (part.StartsWith("F4-", StringComparison.OrdinalIgnoreCase) || part.StartsWith("F5-", StringComparison.OrdinalIgnoreCase))
            return "G.SKILL";
        if (part.StartsWith("CM", StringComparison.OrdinalIgnoreCase)) return "Corsair";
        if (part.StartsWith("KF", StringComparison.OrdinalIgnoreCase) || part.StartsWith("KHX", StringComparison.OrdinalIgnoreCase))
            return "Kingston";
        if (part.StartsWith("CT", StringComparison.OrdinalIgnoreCase)) return "Crucial";
        return string.Empty;
    }

    private static string MemoryTypeName(ushort type) => type switch
    {
        20 => "DDR",
        21 or 22 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "RAM"
    };

    private static string CleanText(string? value) =>
        string.Join(" ", (value ?? string.Empty).Split(CleanTextSeparators, StringSplitOptions.RemoveEmptyEntries));

    private static bool IsPlaceholder(string? value)
    {
        string text = CleanText(value);
        return string.IsNullOrWhiteSpace(text) ||
               text.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
               text.Equals("Default string", StringComparison.OrdinalIgnoreCase) ||
               text.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) ||
               text.Equals("Not Specified", StringComparison.OrdinalIgnoreCase);
    }

    public static long GetTotalPhysicalMemoryMb()
    {
        try
        {
            if (RustNativeCore.TryReadPhysicalMemory(out ulong nativeTotal, out _) && nativeTotal > 0)
                return (long)(nativeTotal / 1048576UL);
            return 0;
        }
        catch { return 0; }
    }

    public static string GetLiveRamSummary() => GetRam();

    private static string GetRam()
    {
        try
        {
            if (RustNativeCore.TryReadMemoryStatus(
                    out ulong nativeTotal, out ulong nativeAvailable, out uint nativeLoad))
            {
                double nativeTotalGb = nativeTotal / 1073741824d;
                double nativeFreeGb = nativeAvailable / 1073741824d;
                double nativeUsedGb = Math.Max(0, nativeTotalGb - nativeFreeGb);
                return $"{nativeUsedGb:0.0} / {nativeTotalGb:0.0} GB • {nativeLoad}% využito";
            }
            return "RAM neuvedena";
        }
        catch { return "RAM neuvedena"; }
    }

    public static string GetLiveDiskSummary() => GetDisk();

    private static string GetDisk()
    {
        try
        {
            string root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = RustNativeCore.TryGetFixedVolumeSnapshot()?.FirstOrDefault(x =>
                string.Equals(x.Name, root, StringComparison.OrdinalIgnoreCase));
            if (drive is { TotalBytes: > 0 })
            {
                double total = drive.Value.TotalBytes / 1073741824d;
                double free = drive.Value.AvailableBytes / 1073741824d;
                return $"{drive.Value.Name} {total - free:0} / {total:0} GB • {free:0} GB volno";
            }
            return "Disk neuveden";
        }
        catch { return "Disk neuveden"; }
    }
    internal static void QueueNetworkSummaryWarmup()
    {
        _ = Task.Run(static () => _ = GetNetwork());
    }

    private static string GetNetwork()
    {
        lock (NetworkSummaryLock)
        {
            if (_networkSummary != null && DateTime.UtcNow - _networkSummaryAt < NetworkSummaryTtl)
                return _networkSummary;

            try
            {
                var adapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
                if (adapters == null)
                {
                    _networkSummary = "Síť neuvedena";
                    _networkSummaryAt = DateTime.UtcNow;
                    return _networkSummary;
                }
                var activeAdapters = adapters.Where(x => x.Status == 1 && x.Type != 24 && x.Type != 131).ToArray();
                if (activeAdapters.Length == 0)
                    _networkSummary = "Síť odpojena";
                else
                {
                    var nic = activeAdapters[0];
                    double mbps = nic.Speed > 0 ? nic.Speed / 1_000_000d : 0;
                    _networkSummary = mbps > 0 ? $"{nic.Name} • {mbps:0} Mb/s" : nic.Name;
                }
            }
            catch
            {
                _networkSummary = "Síť neuvedena";
            }

            _networkSummaryAt = DateTime.UtcNow;
            return _networkSummary;
        }
    }

    private static string GetPowerPlan()
    {
        try { return NativeCore.GetActivePowerSchemeName(); }
        catch { return "Power plan neuveden"; }
    }


    private static string GetGpuNameFast()
    {
        var devices = RustNativeCore.TryGetDeviceInventory("Display")
            ?? RustNativeCore.TryGetDriverInventory();
        if (devices == null) return "GPU neuvedeno";
        var gpu = devices.FirstOrDefault(x =>
            string.Equals(x.DeviceClass, "Display", StringComparison.OrdinalIgnoreCase) &&
            x.ErrorCode == 0 &&
            !x.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(gpu.Name) ? "GPU neuvedeno" : gpu.Name.Trim();
    }
}
