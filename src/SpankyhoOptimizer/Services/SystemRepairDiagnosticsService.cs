using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record RepairDiagnostic(string Area, string State, bool Healthy, string Detail, string? Expected = null, string? Actual = null)
{
    public RepairDiagnostic(string area, string state, bool healthy, string detail)
        : this(area, state, healthy, detail, null, null) { }

    public void Deconstruct(out string area, out string state, out bool healthy, out string detail)
    {
        area = Area;
        state = State;
        healthy = Healthy;
        detail = Detail;
    }
}

public static partial class SystemRepairDiagnosticsService
{
    [GeneratedRegex(@"^\s*disabledynamictick\s+Yes\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BcdDisableDynamicTickRegex();

    [GeneratedRegex(@"^\s*useplatformclock\s+(?:Yes|True|No|False)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BcdUsePlatformClockRegex();

    [GeneratedRegex(@"(?:teredo|isatap|6to4|privacy|temporary|randomize).*?(?:disabled|zakáz|vypnut)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Ipv6TransitionDisabledRegex();
    private static readonly object CacheLock = new();
    private static IReadOnlyList<RepairDiagnostic>? _scanCache;
    private static DateTime _scanCacheAt;
    private static Task<IReadOnlyList<RepairDiagnostic>>? _scanInFlight;
    private static int _scanGeneration;

    private const string BootOptimizePath = @"SOFTWARE\Microsoft\Dfrg\BootOptimizeFunction";
    private const string GameConfigStorePath = @"System\GameConfigStore";
    private const string DwmPath = @"SOFTWARE\Microsoft\Windows\Dwm";
    private const string GraphicsDriversPath = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string ThumbnailCachePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache";
    private const string ThumbnailCacheWowPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache";
    private const string MemoryManagementPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    private const string MultimediaProfilePath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string DesktopPath = @"Control Panel\Desktop";
    private const string ControlPath = @"SYSTEM\CurrentControlSet\Control";
    private const string ReserveManagerPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager";
    private const string WindowsUpdateSettingsPath = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private const string WindowsUpdateAuPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";

    private sealed record BadTweaksRegistry(
        object? BootOptimizeEnable,
        object? GameDvrFseBehaviorMode,
        object? OverlayTestMode,
        object? EnableOverlay,
        object? TdrDelay,
        object? ThumbnailAutorun,
        object? ThumbnailWowAutorun,
        object? DisablePagingExecutive,
        object? SystemResponsiveness,
        object? AutoEndTasks,
        object? HungAppTimeout,
        object? WaitToKillAppTimeout,
        object? WaitToKillServiceTimeout,
        object? SvcHostSplitThresholdInKB,
        object? ShippedWithReserves,
        object? PauseUpdatesExpiryTime,
        object? NoAutoUpdate);

    public static async Task<IReadOnlyList<RepairDiagnostic>> ScanAsync(CancellationToken token = default)
    {
        if (!WorkerExecutionContext.IsWorker) return await WorkerClientService.RunAsync<RepairDiagnostic[]>("repair-scan", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
        return await ScanLocalAsync(token);
    }

    public static async Task<IReadOnlyList<RepairDiagnostic>> ScanCachedAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Task<IReadOnlyList<RepairDiagnostic>> task;
        lock (CacheLock)
        {
            if (_scanCache != null && DateTime.UtcNow - _scanCacheAt < TimeSpan.FromSeconds(20))
                return _scanCache;
            int generation = _scanGeneration;
            // Starting worker IPC may have a synchronous pre-await prelude.
            // Keep it off the caller's WinUI thread and outside CacheLock;
            // the shared Task still guarantees one in-flight scan per generation.
            _scanInFlight ??= Task.Run(() => LoadCachedCoreAsync(generation));
            task = _scanInFlight;
        }
        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _scanGeneration++;
            _scanCache = null;
            _scanCacheAt = default;
            _scanInFlight = null;
        }
    }

    public static async Task<RepairDiagnostic?> VerifyAreaAsync(string area, CancellationToken token = default)
    {
        InvalidateCache();
        var fresh = await ScanAsync(token).ConfigureAwait(false);
        return fresh.FirstOrDefault(x => string.Equals(x.Area, area, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IReadOnlyList<RepairDiagnostic>> LoadCachedCoreAsync(
        int generation, Func<Task<IReadOnlyList<RepairDiagnostic>>>? readOnlyTestLoader = null)
    {
        try
        {
            var result = await (readOnlyTestLoader?.Invoke() ??
                ScanAsync(CancellationToken.None)).ConfigureAwait(false);
            lock (CacheLock)
            {
                if (generation == _scanGeneration)
                {
                    _scanCache = result;
                    _scanCacheAt = DateTime.UtcNow;
                }
            }
            return result;
        }
        finally
        {
            // A failed scan must not poison the next request; an invalidated
            // old scan must not clear the newer generation's in-flight work.
            lock (CacheLock)
                if (generation == _scanGeneration) _scanInFlight = null;
        }
    }

    internal static async Task RunParallelScanCacheSmokeAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Worker IPC must deserialize the six-field record even though it also
        // offers a four-argument compatibility constructor.
        var jsonProbe = new RepairDiagnostic("IPC", "Ready", true, "json", "expected", "actual");
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<RepairDiagnostic>(
            System.Text.Json.JsonSerializer.Serialize(jsonProbe));
        if (roundTrip != jsonProbe)
            throw new InvalidOperationException("RepairDiagnostic worker JSON roundtrip failed.");
        InvalidateCache();

        // Simulate an obsolete delayed worker result and a newer scan without
        // reading or changing actual system configuration.
        var obsoleteSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var currentSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<RepairDiagnostic>> obsolete;
        Task<IReadOnlyList<RepairDiagnostic>> current;
        lock (CacheLock)
        {
            obsolete = LoadCachedCoreAsync(_scanGeneration, () => obsoleteSignal.Task);
            _scanInFlight = obsolete;
        }
        InvalidateCache();
        lock (CacheLock)
        {
            current = LoadCachedCoreAsync(_scanGeneration, () => currentSignal.Task);
            _scanInFlight = current;
        }
        var oldValue = new RepairDiagnostic("Old", "Obsolete", false, "");
        var newValue = new RepairDiagnostic("New", "Ready", true, "");
        obsoleteSignal.SetResult([oldValue]);
        _ = await obsolete.ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_scanCache != null || !ReferenceEquals(_scanInFlight, current))
                throw new InvalidOperationException("Obsolete repair scan overwrote current generation.");
        }
        currentSignal.SetResult([newValue]);
        _ = await current.ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_scanCache == null || _scanCache[0].Area != "New" || _scanInFlight != null)
                throw new InvalidOperationException("Latest repair scan did not persist correctly.");
        }

        // Failed work must clear its in-flight slot so a new scan can retry.
        InvalidateCache();
        var failureSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<RepairDiagnostic>> failed;
        lock (CacheLock)
        {
            failed = LoadCachedCoreAsync(_scanGeneration, () => failureSignal.Task);
            _scanInFlight = failed;
        }
        failureSignal.SetException(new InvalidOperationException("synthetic failure"));
        try { _ = await failed.ConfigureAwait(false); }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic failure") { }
        lock (CacheLock)
        {
            if (_scanInFlight != null || _scanCache != null)
                throw new InvalidOperationException("Failed scan left poisoned cache.");
        }
        InvalidateCache();

        // Real read-only parallel path, with stable seven-area display order.
        var sw = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        TimeSpan cpuBefore = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuBefore)
            ? nativeCpuBefore
            : process.TotalProcessorTime;
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: false);
        var items = await ScanLocalAsync(token).ConfigureAwait(false);
        string[] expected = ["Windows Update", "Microsoft Store", "Explorer", "Network",
            "Škodlivé / zastaralé úpravy", "Game Bar / Capture", "GPU driver"];
        if (items.Count != expected.Length ||
            items.Where((x, i) => !string.Equals(x.Area, expected[i],
                StringComparison.OrdinalIgnoreCase)).Any())
            throw new InvalidOperationException("Repair scan area order/content changed.");
        process.Refresh();
        TimeSpan cpuAfter = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuAfter)
            ? nativeCpuAfter
            : process.TotalProcessorTime;
        double cpuMs = (cpuAfter - cpuBefore).TotalMilliseconds;
        double workingSetMiB = RustNativeCore.TryReadCurrentProcessWorkingSet(out long nativeWorkingSet)
            ? nativeWorkingSet / 1048576d
            : process.WorkingSet64 / 1048576d;
        long allocatedKb = Math.Max(0, GC.GetTotalAllocatedBytes(precise: false) - allocatedBefore) / 1024;
        LogService.Info("performance", "REPAIR_SCAN_PARALLEL_SMOKE_OK areas=" +
            items.Count + " wallMs=" + sw.ElapsedMilliseconds +
            $" cpuMs={cpuMs:F2} allocatedKB={allocatedKb} " +
            $"wsMB={workingSetMiB:F2} privateMB={process.PrivateMemorySize64 / 1048576d:F2}" +
            " generationGuard=true failedRetry=true writes=false");

        // Additional read-only cache semantics regression; run after the
        // timed scan so network cache tests do not skew its measured wall/CPU.
        await NetworkDiagnosticsService.VerifyCacheReadOnlyAsync(token).ConfigureAwait(false);
    }

    internal static async Task<IReadOnlyList<RepairDiagnostic>> ScanLocalAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        // Windows PackageManager, SCM and explorer enumeration were synchronous
        // before the first await, delaying every independent diagnostic probe.
        // Run those three native providers off the caller thread and overlap them
        // with network, BCD, Task Scheduler and GPU reads. Keep display order.
        Task<RepairDiagnostic> service = Task.Run(
            () => CheckServicePair("Windows Update", "wuauserv", "BITS"), token);
        Task<RepairDiagnostic> store = Task.Run(CheckStore, token);
        Task<RepairDiagnostic> explorer = Task.Run(CheckExplorer, token);
        // Both async methods perform synchronous provider setup before their
        // first await (ping initialization, BCD/WMI/registry probes). Schedule
        // them off the caller thread to bound first-dispatch latency.
        Task<RepairDiagnostic> network = Task.Run(() => CheckNetworkAsync(token), token);
        Task<RepairDiagnostic> drift = Task.Run(() => CheckBadTweaksAsync(token), token);
        var gameBar = CheckGameBar();
        Task<RepairDiagnostic> graphics = CheckNvidiaAsync(token);
        double dispatchMs = sw.Elapsed.TotalMilliseconds;
        RepairDiagnostic[] completed = await Task.WhenAll(
            service, store, explorer, network, drift, graphics).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        // Preserve the display order while using the awaited results directly.
        // Consume the values returned by the completed aggregate, without synchronous accessors.
        var result = new[]
        {
            completed[0], completed[1], completed[2], completed[3],
            completed[4], gameBar, completed[5]
        };
        LogService.Info("performance", "REPAIR_SCAN_PARALLEL ms=" +
            sw.ElapsedMilliseconds + $" dispatchMs={dispatchMs:F2} areas=" + result.Length);
        return result;
    }

    private static RepairDiagnostic CheckServicePair(string area, string a, string b)
    {
        var statuses = RustNativeCore.TryGetServiceStatuses(new[] { a, b }) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        if (statuses is null || !statuses.TryGetValue(a, out ServiceControllerStatus statusA) ||
            !statuses.TryGetValue(b, out ServiceControllerStatus statusB))
            return new(area, "Unknown", false, "Stav služeb nelze ověřit přes NativeCore.");

        if (!RustNativeCore.TryQueryServiceStartType(a, out uint startA, out int errorA))
            return new(area, "Unknown", false, $"{a}: typ spuštění nelze ověřit (Win32 {errorA}).");
        if (!RustNativeCore.TryQueryServiceStartType(b, out uint startB, out int errorB))
            return new(area, "Unknown", false, $"{b}: typ spuštění nelze ověřit (Win32 {errorB}).");
        if (startA > (uint)ServiceStartMode.Disabled || startB > (uint)ServiceStartMode.Disabled)
            return new(area, "Unknown", false, "NativeCore vrátil neznámý typ spuštění služby.");

        bool ok = startA != (uint)ServiceStartMode.Disabled &&
                  startB != (uint)ServiceStartMode.Disabled;
        string actual = $"{a}: {statusA}/{(ServiceStartMode)startA} • " +
                        $"{b}: {statusB}/{(ServiceStartMode)startB}";
        return new(area, ok ? "Ready" : "Needs attention", ok, actual,
            "Obě služby nesmí být zakázané", actual);
    }

    private static RepairDiagnostic CheckStore()
    {
        try
        {
            var pm = new PackageManager();
            bool found = pm.FindPackagesForUser(string.Empty, "Microsoft.WindowsStore_8wekyb3d8bbwe").Any();
            string actual = found ? "Balíček Microsoft Store je přítomný" : "Balíček Microsoft Store chybí";
            return new("Microsoft Store", found ? "Installed" : "Missing", found,
                found ? "Windows Store package je přítomný." : "Windows Store package nebyl nalezen.",
                "Balíček Microsoft Store je nainstalovaný", actual);
        }
        catch (Exception ex) { return new("Microsoft Store", "Unknown", false, ex.Message); }
    }

    private static RepairDiagnostic CheckExplorer()
    {
        bool running = AiThirdPartyIdlePolicy.HasAnyRunningProcess("explorer");
        string actual = running ? "explorer.exe běží" : "explorer.exe neběží";
        return new("Explorer", running ? "Running" : "Stopped", running,
            running ? "explorer.exe běží." : "Explorer neběží.",
            "explorer.exe běží", actual);
    }

    private static async Task<RepairDiagnostic> CheckNetworkAsync(CancellationToken token)
    {
        // Health status still uses all eight samples and the same 25% loss
        // threshold; only its pacing is shorter than the 80ms jitter/latency
        // benchmark. Preserve distinct cache keys for different pacing.
        var sw = Stopwatch.StartNew();
        var r = await NetworkDiagnosticsService.MeasureAsync(
            samples: 8, token: token, intervalMs: 30).ConfigureAwait(false);
        LogService.Info("performance",
            $"REPAIR_NETWORK_PROBE ms={sw.ElapsedMilliseconds} samples={r.Sent} intervalMs=30");
        bool ok = r.Received > 0 && r.LossPercent < 25;
        string actual = r.Received > 0 ? $"{r.Target} • {r.AvgMs:0.0} ms • ztráta {r.LossPercent:0.0} %" : "Bez odpovědi";
        return new("Network", ok ? "Online" : "Needs attention", ok,
            r.Received > 0 ? $"{r.Target} • {r.AvgMs:0.0} ms • loss {r.LossPercent:0.0} %" : "Diagnostický cíl neodpověděl.",
            "Síť odpovídá a ztrátovost je pod 25 %", actual);
    }

    internal static IReadOnlyList<string> GetDisabledActiveNetworkBindings(CancellationToken token = default) =>
        NativeNetworkBindingRepairService.ReadDisabled(token);

    private static async Task<RepairDiagnostic> CheckBadTweaksAsync(CancellationToken token)
    {
        var issues = new List<string>();
        // A probe that could not answer is not a clean result. Every provider
        // below records its name here instead of swallowing the failure, so an
        // unavailable source yields "Unknown" rather than a false "Clean".
        var unverifiable = new List<string>();

        // Start independent read-only providers once, while evaluating cheap
        // registry flags. They overlap WMI, BCD, netsh and TaskScheduler COM
        // latency rather than serially waiting between queries.
        var bindingProbe = Task.Run(() => GetDisabledActiveNetworkBindings(token), token);
        var bcdProbe = BcdEditStateService.GetCurrentAsync(token);
        var transitionProbe = NetworkTransitionStateService.GetAsync(token);
        var maintenanceProbe = new TaskSchedulerService().GetBasicAsync(false, token);
        // Overlap independent memory-state probes with the registry/service inventory.
        // Both tasks are observed below even when a provider is unavailable.
        var compressionProbe = WindowsActions.GetMemoryCompressionAsync(token);
        var memoryProbe = MemoryStateService.ReadAsync(token);

        // Read Microsoft_NetAdapterBindingSettingData through Windows WMI directly.
        // Avoid launching powershell.exe for an ordinary diagnostic probe.
        try
        {
            issues.AddRange(await bindingProbe.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // An unavailable WMI provider must not abort unrelated repair diagnostics
            // or be reported as an incorrectly healthy network configuration.
            LogService.Info("repair", "Native network binding query unavailable: " + ex.Message);
            issues.Add("Network binding status could not be verified");
        }

        string bcd = await bcdProbe.ConfigureAwait(false);
        bool timerOverride = RustNativeCore.TryReadBcdTimerOverride(bcd, out bool nativeOverride)
            ? nativeOverride
            : BcdDisableDynamicTickRegex().IsMatch(bcd) ||
              BcdUsePlatformClockRegex().IsMatch(bcd);
        if (timerOverride)
            issues.Add("BCD timer override (Dynamic Tick / HPET)");

        BadTweaksRegistry registry = ReadBadTweaksRegistry();
        if (string.Equals(registry.BootOptimizeEnable?.ToString(), "N", StringComparison.OrdinalIgnoreCase))
            issues.Add("BootOptimizeFunction disabled");

        // Every read below coerces instead of converting: a patched tweak can be
        // REG_BINARY or REG_MULTI_SZ, and an unhandled conversion here would
        // cancel the whole scan after the issues already found. The fallback is
        // the value Windows itself uses when the entry is absent, so an
        // unreadable type is judged exactly like a missing one.
        int responsiveness = RustNativeCore.TryCoerceDword(registry.SystemResponsiveness) ?? 20;
        bool hasHung = int.TryParse(registry.HungAppTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hung);
        bool hasWaitApp = int.TryParse(registry.WaitToKillAppTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int waitApp);
        bool hasWaitSvc = int.TryParse(registry.WaitToKillServiceTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int waitSvc);
        bool hasSplitInt = registry.SvcHostSplitThresholdInKB is int split;
        int splitRaw = hasSplitInt ? (int)registry.SvcHostSplitThresholdInKB! : 0;

        int ramKb = 0;
        int splitIntValue = 0;
        bool memoryProbeOk = false;
        try
        {
            var memory = await memoryProbe.ConfigureAwait(false);
            splitIntValue = Convert.ToInt32(registry.SvcHostSplitThresholdInKB ?? 0, CultureInfo.InvariantCulture);
            ramKb = checked((int)Math.Round(memory.TotalRamGb * 1024d * 1024d));
            memoryProbeOk = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("SvcHostSplitThresholdInKB");
            LogService.Info("repair", "Read-only memory size comparison unavailable: " + ex.Message);
        }

        var nativeInput = new RustNativeCore.RepairBadTweaksInput
        {
            GameDvrFseMode = RustNativeCore.TryCoerceDword(registry.GameDvrFseBehaviorMode) ?? -1,
            OverlayTestMode = RustNativeCore.TryCoerceDword(registry.OverlayTestMode) ?? 0,
            EnableOverlay = RustNativeCore.TryCoerceDword(registry.EnableOverlay) ?? 1,
            HasTdrDelay = registry.TdrDelay != null ? (byte)1 : (byte)0,
            AutoEndTasksIsOne = string.Equals(registry.AutoEndTasks?.ToString(), "1", StringComparison.Ordinal) ? (byte)1 : (byte)0,
            HasHungAppTimeout = hasHung ? (byte)1 : (byte)0,
            HasWaitToKillAppTimeout = hasWaitApp ? (byte)1 : (byte)0,
            HasWaitToKillServiceTimeout = hasWaitSvc ? (byte)1 : (byte)0,
            HasSvcHostSplitInt = hasSplitInt ? (byte)1 : (byte)0,
            ThumbnailAutorun = RustNativeCore.TryCoerceDword(registry.ThumbnailAutorun) ?? 3,
            ThumbnailWowAutorun = RustNativeCore.TryCoerceDword(registry.ThumbnailWowAutorun) ?? 3,
            DisablePagingExecutive = RustNativeCore.TryCoerceDword(registry.DisablePagingExecutive) ?? 0,
            SystemResponsiveness = responsiveness,
            HungAppTimeout = hung,
            WaitToKillAppTimeout = waitApp,
            WaitToKillServiceTimeout = waitSvc,
            SvcHostSplitRaw = splitRaw,
            SvcHostSplitIntValue = memoryProbeOk ? splitIntValue : 0,
            RamKb = memoryProbeOk ? ramKb : 0,
            ShippedWithReserves = RustNativeCore.TryCoerceDword(registry.ShippedWithReserves) ?? 1,
            NoAutoUpdate = RustNativeCore.TryCoerceDword(registry.NoAutoUpdate) ?? 0
        };

        if (RustNativeCore.TryRepairEvalBadTweaksRegistry(in nativeInput, out uint nativeFlags))
        {
            if ((nativeFlags & RustNativeCore.RepairFlagGameDvrFseOverride) != 0)
                issues.Add("Fullscreen Optimization compatibility override");
            if ((nativeFlags & RustNativeCore.RepairFlagMpoDisabledOverride) != 0)
                issues.Add("MPO disabled override");
            if ((nativeFlags & RustNativeCore.RepairFlagTdrDelayOverride) != 0)
                issues.Add("TdrDelay legacy GPU timeout override");
            if ((nativeFlags & RustNativeCore.RepairFlagThumbnailAutorun) != 0)
                issues.Add("Thumbnail cache auto-clean enabled");
            if ((nativeFlags & RustNativeCore.RepairFlagThumbnailWowAutorun) != 0)
                issues.Add("Thumbnail cache auto-clean enabled");

            if (RustNativeCore.TryQueryServiceStartType("MMCSS", out uint mmcssStart, out _) &&
                mmcssStart == (uint)ServiceStartMode.Disabled)
                issues.Add("MMCSS service disabled");

            if ((nativeFlags & RustNativeCore.RepairFlagDisablePagingExecutive) != 0)
                issues.Add("DisablePagingExecutive legacy tweak");
            if ((nativeFlags & RustNativeCore.RepairFlagSystemResponsivenessOverride) != 0)
                issues.Add("SystemResponsiveness legacy override=" + responsiveness);
            if ((nativeFlags & RustNativeCore.RepairFlagAutoEndTasks) != 0)
                issues.Add("AutoEndTasks aggressive shutdown override");
            if ((nativeFlags & RustNativeCore.RepairFlagHungAppTimeoutAggressive) != 0)
                issues.Add("HungAppTimeout aggressive override=" + hung);
            if ((nativeFlags & RustNativeCore.RepairFlagWaitToKillAppAggressive) != 0)
                issues.Add("WaitToKillAppTimeout aggressive override=" + waitApp);
            if ((nativeFlags & RustNativeCore.RepairFlagWaitToKillSvcOverride) != 0)
                issues.Add("WaitToKillServiceTimeout non-default override=" + waitSvc);
            if ((nativeFlags & RustNativeCore.RepairFlagSvcHostSplitUintMax) != 0)
                issues.Add("SvcHostSplitThresholdInKB forces shared service hosts (0xFFFFFFFF)");

            try
            {
                string memoryCompression = await compressionProbe.ConfigureAwait(false);
                if (!memoryCompression.Contains("True", StringComparison.OrdinalIgnoreCase))
                    issues.Add("Memory Compression disabled");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                unverifiable.Add("Memory compression");
                LogService.Info("repair", "Read-only memory compression query unavailable: " + ex.Message);
            }

            if ((nativeFlags & RustNativeCore.RepairFlagSvcHostSplitRamSized) != 0)
                issues.Add("SvcHostSplitThresholdInKB RAM-sized legacy override");

            foreach (string serviceName in new[] { "DoSvc", "UsoSvc", "WaaSMedicSvc", "StorSvc", "ClipSVC", "InstallService", "LanmanServer", "PolicyAgent", "IKEEXT", "AppReadiness" })
            {
                if (RustNativeCore.TryQueryServiceStartType(serviceName, out uint startType, out _) &&
                    startType == (uint)ServiceStartMode.Disabled)
                    issues.Add(serviceName + " service disabled");
            }

            if ((nativeFlags & RustNativeCore.RepairFlagReservedStorageDisabled) != 0)
                issues.Add("Reserved Storage disabled");

            string? raw = registry.PauseUpdatesExpiryTime?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
                issues.Add("Windows Update paused for years");
            if ((nativeFlags & RustNativeCore.RepairFlagWuNoAutoUpdate) != 0)
                issues.Add("Windows Update NoAutoUpdate legacy policy");
        }
        else
        {
            if (nativeInput.GameDvrFseMode == 2)
                issues.Add("Fullscreen Optimization compatibility override");

            if (nativeInput.OverlayTestMode == 5 || nativeInput.EnableOverlay == 0)
                issues.Add("MPO disabled override");

            if (registry.TdrDelay != null)
                issues.Add("TdrDelay legacy GPU timeout override");

            if (nativeInput.ThumbnailAutorun != 0)
                issues.Add("Thumbnail cache auto-clean enabled");
            if (nativeInput.ThumbnailWowAutorun != 0)
                issues.Add("Thumbnail cache auto-clean enabled");

            if (RustNativeCore.TryQueryServiceStartType("MMCSS", out uint mmcssStart, out _) &&
                mmcssStart == (uint)ServiceStartMode.Disabled)
                issues.Add("MMCSS service disabled");

            if (nativeInput.DisablePagingExecutive != 0)
                issues.Add("DisablePagingExecutive legacy tweak");

            if (responsiveness != 20)
                issues.Add("SystemResponsiveness legacy override=" + responsiveness);

            if (nativeInput.AutoEndTasksIsOne != 0)
                issues.Add("AutoEndTasks aggressive shutdown override");
            if (hasHung && hung <= 2000)
                issues.Add("HungAppTimeout aggressive override=" + hung);
            if (hasWaitApp && waitApp <= 2000)
                issues.Add("WaitToKillAppTimeout aggressive override=" + waitApp);
            if (hasWaitSvc && waitSvc != WindowsDefaultGuardService.ServiceShutdownDefaultMs)
                issues.Add("WaitToKillServiceTimeout non-default override=" + waitSvc);
            if (hasSplitInt && unchecked((uint)splitRaw) == uint.MaxValue)
                issues.Add("SvcHostSplitThresholdInKB forces shared service hosts (0xFFFFFFFF)");

            try
            {
                string memoryCompression = await compressionProbe.ConfigureAwait(false);
                if (!memoryCompression.Contains("True", StringComparison.OrdinalIgnoreCase))
                    issues.Add("Memory Compression disabled");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                unverifiable.Add("Memory compression");
                LogService.Info("repair", "Read-only memory compression query unavailable: " + ex.Message);
            }

            if (memoryProbeOk && splitIntValue > 0 && ramKb > 0 &&
                Math.Abs((long)splitIntValue - ramKb) <= Math.Max(65536L, ramKb / 20L))
                issues.Add("SvcHostSplitThresholdInKB RAM-sized legacy override");

            foreach (string serviceName in new[] { "DoSvc", "UsoSvc", "WaaSMedicSvc", "StorSvc", "ClipSVC", "InstallService", "LanmanServer", "PolicyAgent", "IKEEXT", "AppReadiness" })
            {
                if (RustNativeCore.TryQueryServiceStartType(serviceName, out uint startType, out _) &&
                    startType == (uint)ServiceStartMode.Disabled)
                    issues.Add(serviceName + " service disabled");
            }

            if (nativeInput.ShippedWithReserves == 0)
                issues.Add("Reserved Storage disabled");

            string? raw = registry.PauseUpdatesExpiryTime?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
                issues.Add("Windows Update paused for years");
            if (nativeInput.NoAutoUpdate == 1)
                issues.Add("Windows Update NoAutoUpdate legacy policy");
        }

        try
        {
            var transition = await transitionProbe.ConfigureAwait(false);
            // Preserve native labels rather than splitting localized netsh
            // output; a failed query is unknown, never silently treated as clean.
            string combined = transition.Combined.StdOut;
            if (!transition.Combined.Success || string.IsNullOrWhiteSpace(combined))
                unverifiable.Add("IPv6 transition/privacy");
            else if (RustNativeCore.TryReadIpv6TransitionDisabled(combined, out bool nativeDisabled)
                         ? nativeDisabled
                         : Ipv6TransitionDisabledRegex().IsMatch(combined))
                issues.Add("IPv6 transition/privacy legacy disable");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("IPv6 transition/privacy");
            LogService.Info("repair", "Read-only IPv6 transition query unavailable: " + ex.Message);
        }

        try
        {
            var tasks = await maintenanceProbe.ConfigureAwait(false);
            foreach (var task in tasks.Where(x => IsCriticalMaintenanceTask(x) && !x.Enabled).Take(12))
                issues.Add("Disabled maintenance task: " + task.Path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("Naplánované údržby");
            LogService.Info("repair", "Read-only maintenance task inventory unavailable: " + ex.Message);
        }

        bool healthy = issues.Count == 0 && unverifiable.Count == 0;
        string actual = issues.Count > 0 ? string.Join(" • ", issues) :
            unverifiable.Count > 0 ? "Nepodařilo se ověřit: " + string.Join(" • ", unverifiable) :
            "Bez nalezeného driftu";
        string status = healthy ? "Clean" : issues.Count > 0 ? "Needs repair" : "Unknown";
        if (RustNativeCore.TryRepairClassifyScanStatus(issues.Count, unverifiable.Count, out int nativeStatus))
        {
            status = nativeStatus switch
            {
                RustNativeCore.RepairScanStatusClean => "Clean",
                RustNativeCore.RepairScanStatusNeedsRepair => "Needs repair",
                _ => "Unknown"
            };
        }
        return new("Škodlivé / zastaralé úpravy", status, healthy,
            healthy ? "Nebyl nalezen tweak, který by zbytečně omezoval výkon nebo síť." : actual,
            "Výchozí bezpečné hodnoty bez agresivních override", actual);
    }

    private static BadTweaksRegistry ReadBadTweaksRegistry() =>
        TryReadBadTweaksRegistryNative(out var snapshot) ? snapshot : ReadBadTweaksRegistryManaged();

    private static bool TryReadBadTweaksRegistryNative(out BadTweaksRegistry snapshot)
    {
        object?[]? boot = TryReadRegistryObjects(RegistryHive.LocalMachine, BootOptimizePath, "Enable");
        object?[]? game = TryReadRegistryObjects(RegistryHive.CurrentUser, GameConfigStorePath, "GameDVR_FSEBehaviorMode");
        object?[]? dwm = TryReadRegistryObjects(RegistryHive.LocalMachine, DwmPath, "OverlayTestMode", "EnableOverlay");
        object?[]? graphics = TryReadRegistryObjects(RegistryHive.LocalMachine, GraphicsDriversPath, "TdrDelay");
        object?[]? thumbnail = TryReadRegistryObjects(RegistryHive.LocalMachine, ThumbnailCachePath, "Autorun");
        object?[]? thumbnailWow = TryReadRegistryObjects(RegistryHive.LocalMachine, ThumbnailCacheWowPath, "Autorun");
        object?[]? memory = TryReadRegistryObjects(RegistryHive.LocalMachine, MemoryManagementPath, "DisablePagingExecutive");
        object?[]? multimedia = TryReadRegistryObjects(RegistryHive.LocalMachine, MultimediaProfilePath, "SystemResponsiveness");
        object?[]? desktop = TryReadRegistryObjects(RegistryHive.CurrentUser, DesktopPath, "AutoEndTasks", "HungAppTimeout", "WaitToKillAppTimeout");
        object?[]? control = TryReadRegistryObjects(RegistryHive.LocalMachine, ControlPath, "WaitToKillServiceTimeout", "SvcHostSplitThresholdInKB");
        object?[]? reserve = TryReadRegistryObjects(RegistryHive.LocalMachine, ReserveManagerPath, "ShippedWithReserves");
        object?[]? update = TryReadRegistryObjects(RegistryHive.LocalMachine, WindowsUpdateSettingsPath, "PauseUpdatesExpiryTime");
        object?[]? au = TryReadRegistryObjects(RegistryHive.LocalMachine, WindowsUpdateAuPath, "NoAutoUpdate");

        if (boot is null || game is null || dwm is null || graphics is null || thumbnail is null ||
            thumbnailWow is null || memory is null || multimedia is null || desktop is null ||
            control is null || reserve is null || update is null || au is null)
        {
            snapshot = null!;
            return false;
        }

        snapshot = new BadTweaksRegistry(
            boot[0], game[0], dwm[0], dwm[1], graphics[0], thumbnail[0], thumbnailWow[0],
            memory[0], multimedia[0], desktop[0], desktop[1], desktop[2], control[0], control[1],
            reserve[0], update[0], au[0]);
        return true;
    }

    private static object?[]? TryReadRegistryObjects(
        RegistryHive hive, string subkey, params string[] names)
    {
        RustNativeCore.RegistryValuesSnapshot? snapshot =
            RustNativeCore.TryReadRegistryValues(hive, RegistryView.Default, subkey, names);
        // GetValue expands REG_EXPAND_SZ; keep the managed fallback for that kind.
        if (snapshot is null || snapshot.Value.Values.Any(value => value.Kind == 2)) return null;
        return snapshot.Value.Values.Select(value => value.Value).ToArray();
    }

    private static BadTweaksRegistry ReadBadTweaksRegistryManaged()
    {
        using var boot = Registry.LocalMachine.OpenSubKey(BootOptimizePath);
        using var game = Registry.CurrentUser.OpenSubKey(GameConfigStorePath);
        using var dwm = Registry.LocalMachine.OpenSubKey(DwmPath);
        using var graphics = Registry.LocalMachine.OpenSubKey(GraphicsDriversPath);
        using var thumbnail = Registry.LocalMachine.OpenSubKey(ThumbnailCachePath);
        using var thumbnailWow = Registry.LocalMachine.OpenSubKey(ThumbnailCacheWowPath);
        using var memory = Registry.LocalMachine.OpenSubKey(MemoryManagementPath);
        using var multimedia = Registry.LocalMachine.OpenSubKey(MultimediaProfilePath);
        using var desktop = Registry.CurrentUser.OpenSubKey(DesktopPath);
        using var control = Registry.LocalMachine.OpenSubKey(ControlPath);
        using var reserve = Registry.LocalMachine.OpenSubKey(ReserveManagerPath);
        using var update = Registry.LocalMachine.OpenSubKey(WindowsUpdateSettingsPath);
        using var au = Registry.LocalMachine.OpenSubKey(WindowsUpdateAuPath);
        return new BadTweaksRegistry(
            boot?.GetValue("Enable"),
            game?.GetValue("GameDVR_FSEBehaviorMode"),
            dwm?.GetValue("OverlayTestMode"),
            dwm?.GetValue("EnableOverlay"),
            graphics?.GetValue("TdrDelay"),
            thumbnail?.GetValue("Autorun"),
            thumbnailWow?.GetValue("Autorun"),
            memory?.GetValue("DisablePagingExecutive"),
            multimedia?.GetValue("SystemResponsiveness"),
            desktop?.GetValue("AutoEndTasks"),
            desktop?.GetValue("HungAppTimeout"),
            desktop?.GetValue("WaitToKillAppTimeout"),
            control?.GetValue("WaitToKillServiceTimeout"),
            control?.GetValue("SvcHostSplitThresholdInKB"),
            reserve?.GetValue("ShippedWithReserves"),
            update?.GetValue("PauseUpdatesExpiryTime"),
            au?.GetValue("NoAutoUpdate"));
    }

    private static bool IsCriticalMaintenanceTask(TaskInfo task)
    {
        if (RustNativeCore.TryRepairIsCriticalMaintenanceTask(task.Path, out bool isCritical))
            return isCritical;
        return task.Path.Equals(@"\Microsoft\Windows\Defrag\ScheduledDefrag", StringComparison.OrdinalIgnoreCase) ||
               task.Path.StartsWith(@"\Microsoft\Windows\UpdateAssistant\", StringComparison.OrdinalIgnoreCase);
    }

    private static RepairDiagnostic CheckGameBar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR");
            object? value = key?.GetValue("AppCaptureEnabled");
            return new("Game Bar / Capture", "Detected", true, value == null ? "Windows default" : "AppCaptureEnabled=" + value);
        }
        catch (Exception ex) { return new("Game Bar / Capture", "Unknown", false, ex.Message); }
    }

    private static async Task<RepairDiagnostic> CheckNvidiaAsync(CancellationToken token)
    {
        try
        {
            var gpu = await GpuDriverService.DetectPrimaryGpuAsync(token);
            if (gpu == null) return new("GPU driver", "Not detected", false, "GPU nebyla detekována.");
            bool healthy = !string.IsNullOrWhiteSpace(gpu.DisplayVersion);
            return new("GPU driver", healthy ? "Installed" : "Needs attention", healthy, gpu.Name + " • " + gpu.DisplayVersion);
        }
        catch (Exception ex) { return new("GPU driver", "Unknown", false, ex.Message); }
    }

    public static async Task RepairBadTweaksAsync(CancellationToken token = default)
    {
        if (!WorkerExecutionContext.IsWorker)
        {
            // A lost worker answer does not undo repairs the worker already
            // applied; the scan cache must go either way.
            try
            {
                await WorkerClientService.RunAsync<WorkerAck>("repair-bad-tweaks", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
            }
            finally
            {
                InvalidateCache();
            }
            return;
        }
        await RepairBadTweaksLocalAsync(token).ConfigureAwait(false);
    }

    // The Windows Service Control Manager already has a trusted native wrapper.
    // Read back every change instead of relying on localized sc.exe output.
    private static void SetServiceStartModeNative(string name, uint startMode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (startMode is not (2u or 3u))
            throw new ArgumentOutOfRangeException(nameof(startMode), "Repair permits only Automatic or Manual.");
        if (!NativeCore.ChangeServiceStartType(name, startMode, out int error))
            throw new System.ComponentModel.Win32Exception(error, "Cannot restore service " + name);
        int? actual = ServiceSafetyService.ReadStartType(name);
        if (actual != startMode)
            throw new InvalidOperationException("Service start-mode read-back mismatch: " + name +
                " expected=" + startMode + " actual=" + (actual?.ToString() ?? "missing"));
    }

    internal static void VerifyNativeServiceRepairReadOnly()
    {
        // No write operations: validate the same registry/status providers as the
        // real repair action, on the existing MMCSS Windows service.
        var statuses = RustNativeCore.TryGetServiceStatuses(new[] { "MMCSS" }) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        if (statuses is null || !statuses.TryGetValue("MMCSS", out ServiceControllerStatus status))
            throw new InvalidOperationException("Native service status snapshot unavailable for MMCSS.");
        if (!RustNativeCore.TryQueryServiceStartType("MMCSS", out uint startType, out int error))
            throw new System.ComponentModel.Win32Exception(error, "Cannot query MMCSS service start type.");
        if (startType > (uint)ServiceStartMode.Disabled)
            throw new InvalidOperationException("Native service start type is invalid for MMCSS.");
        int? registryMode = ServiceSafetyService.ReadStartType("MMCSS");
        if (registryMode == null || registryMode != (int)startType)
            throw new InvalidOperationException("Native service state provider mismatch for MMCSS.");
        if (status is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped or
            ServiceControllerStatus.Paused or ServiceControllerStatus.StartPending or
            ServiceControllerStatus.StopPending or ServiceControllerStatus.ContinuePending or
            ServiceControllerStatus.PausePending))
            throw new InvalidOperationException("Native service status is invalid for MMCSS.");
    }

    internal static async Task<WorkerAck> RepairBadTweaksLocalAsync(CancellationToken token = default)
    {
        // Explicit repair only: WMI's native binding Enable method replaces
        // the external PowerShell pipeline. Verify changes and roll back any
        // partially changed binding if the provider reports an error.
        await Task.Run(() => NativeNetworkBindingRepairService.EnableDisabled(token), token)
            .ConfigureAwait(false);

        foreach (string arg in new[] { "/deletevalue disabledynamictick", "/deletevalue useplatformclock" })
        {
            var bcd = await ProcessRunner.RunAsync("bcdedit.exe", arg, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            // The read-back is a read, and the setting it looks for is one the
            // core names, so it does not need a process of its own. The tool
            // stays behind it for a core that cannot answer, and its failure
            // still aborts: an unread store is not proof that anything was
            // removed.
            string? current = RustNativeCore.TryGetBcdCurrentRows();
            if (current is null)
            {
                var again = await ProcessRunner.RunAsync("bcdedit.exe", "/enum {current}", TimeSpan.FromSeconds(20), token)
                    .ConfigureAwait(false);
                if (!again.Success) throw new InvalidOperationException(again.StdErr + again.StdOut);
                current = again.StdOut;
            }
            string name = arg["/deletevalue ".Length..];
            bool stillPresent = RustNativeCore.TryReadBcdSettingLinePresent(
                current, name, out bool nativePresent)
                    ? nativePresent
                    : System.Text.RegularExpressions.Regex.IsMatch(current,
                        @"(?im)^\s*" + System.Text.RegularExpressions.Regex.Escape(name) + @"\s+",
                        System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(500));
            // The delete before this verdict is already committed to the BCD
            // store, so the state cache must not keep vouching for the old one
            // even when this or the next iteration aborts.
            BcdEditStateService.Invalidate();
            if (stillPresent)
                throw new InvalidOperationException("BCD read-back nepotvrdil odstranění " + name + ": " + bcd.StdErr + bcd.StdOut);
        }

        using (var boot = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Dfrg\BootOptimizeFunction", true))
            boot.SetValue("Enable", "Y", RegistryValueKind.String);

        // Fullscreen compatibility override is managed by the user's
        // approved Windows Default Guard group, with rollback journaling.
        using (var dwm = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\Dwm", true))
        {
            dwm.DeleteValue("OverlayTestMode", false);
            dwm.DeleteValue("EnableOverlay", false);
        }

        // TdrDelay is repaired by Windows Default Guard only when approved,
        // using its precise type check, write-ahead journal and readback.

        foreach (string thumbPath in new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache"
        })
        {
            using var thumb = Registry.LocalMachine.CreateSubKey(thumbPath, true);
            thumb.SetValue("Autorun", 0, RegistryValueKind.DWord);
        }

        // Native Service Control Manager avoids launching sc.exe for an idempotent repair.
        SetServiceStartModeNative("MMCSS", 2u, token);
        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var mmcss = new ServiceController("MMCSS");
            mmcss.Refresh();
            if (mmcss.Status == ServiceControllerStatus.Stopped) mmcss.Start();
            if (mmcss.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StartPending)
                mmcss.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            mmcss.Refresh();
            if (mmcss.Status != ServiceControllerStatus.Running)
                throw new InvalidOperationException("MMCSS se nepodařilo spustit: " + mmcss.Status);
        }, token).ConfigureAwait(false);

        // One approved source of truth for shared Windows-default registry
        // values. The guard journals BEFORE changes, verifies each readback
        // and respects disabled groups. Fixer does not bypass user consent.
        WindowsDefaultGuardService.RepairApprovedOnce(token);
        await WindowsActions.SetMemoryCompressionAsync(true, token).ConfigureAwait(false);

        try
        {
            var memory = await MemoryStateService.ReadAsync(token).ConfigureAwait(false);
            using var control = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control", writable: false);
            int value = Convert.ToInt32(control?.GetValue("SvcHostSplitThresholdInKB") ?? 0);
            int ramKb = checked((int)Math.Round(memory.TotalRamGb * 1024d * 1024d));
            if (WindowsDefaultGuardService.IsLegacyRamSizedSvcHostOverride(value, ramKb))
                WindowsDefaultGuardService.RestoreLegacyRamSizedSvcHostOverride(value, token);
        }
        catch { }

        foreach (var (serviceName, targetStart) in new[]
        {
            ("DoSvc", "demand"),
            ("UsoSvc", "auto"),
            ("WaaSMedicSvc", "demand"),
            ("StorSvc", "demand"),
            ("ClipSVC", "demand"),
            ("InstallService", "demand"),
            ("PolicyAgent", "demand"),
            ("IKEEXT", "demand"),
            ("AppReadiness", "demand"),
            ("LanmanServer", "auto")
        })
        {
            if (ServiceSafetyService.ReadStartType(serviceName) != 4)
                continue;

            SetServiceStartModeNative(serviceName, targetStart == "auto" ? 2u : 3u, token);
        }

        foreach (string args in new[]
        {
            "int teredo set state default",
            "int ipv6 isatap set state default",
            "int ipv6 6to4 set state state=default",
            "int ipv6 set privacy state=enabled",
            "int ipv6 set global randomizeidentifier=enabled"
        })
        {
            var net = await ProcessRunner.RunAsync("netsh.exe", args, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            if (!net.Success) throw new InvalidOperationException(args + ": " + net.StdErr + net.StdOut);
        }
        NetworkTransitionStateService.Invalidate();

        using (var reserve = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", true))
            reserve.SetValue("ShippedWithReserves", 1, RegistryValueKind.DWord);

        using (var ux = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", writable: true))
        {
            string? raw = ux?.GetValue("PauseUpdatesExpiryTime")?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
            {
                foreach (string name in new[] { "PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime" })
                    ux?.DeleteValue(name, false);
            }
        }
        using (var au = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", writable: true))
        {
            if ((RustNativeCore.TryCoerceDword(au?.GetValue("NoAutoUpdate")) ?? 0) == 1)
                au?.DeleteValue("NoAutoUpdate", false);
        }

        var scheduler = new TaskSchedulerService();
        var allTasks = await scheduler.GetBasicAsync(false, token).ConfigureAwait(false);
        var disabledCritical = allTasks.Where(IsCriticalMaintenanceTask).Where(x => !x.Enabled)
            .Select(x => (x.Path, true)).ToArray();
        if (disabledCritical.Length > 0)
        {
            var errors = await scheduler.SetEnabledBatchAsync(disabledCritical, token).ConfigureAwait(false);
            if (errors.Length > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Take(8)));
        }

        InvalidateCache();
        return new WorkerAck();
    }

    public static async Task FlushNetworkAsync(CancellationToken token = default)
    {
        if (!WorkerExecutionContext.IsWorker) { await WorkerClientService.RunAsync<WorkerAck>("repair-network", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false); return; }
        await FlushNetworkLocalAsync(token);
    }

    internal static async Task<WorkerAck> FlushNetworkLocalAsync(CancellationToken token = default)
    {
        // DnsFlushResolverCache is the whole of `ipconfig /flushdns`; the tool stays
        // for an older native core or a refused call, with the same failure text.
        if (!RustNativeCore.TryFlushDnsCache(out int flushCode) || flushCode != 0)
        {
            var dns = await ProcessRunner.RunAsync("ipconfig.exe", "/flushdns", TimeSpan.FromSeconds(20), token);
            if (!dns.Success) throw new InvalidOperationException(dns.StdErr + dns.StdOut);
        }
        var winsock = await ProcessRunner.RunAsync("netsh.exe", "winsock reset", TimeSpan.FromSeconds(25), token);
        if (!winsock.Success) throw new InvalidOperationException(winsock.StdErr + winsock.StdOut);
        return new WorkerAck();
    }
}
