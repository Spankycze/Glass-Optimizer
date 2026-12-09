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

public static partial class SystemRepairDiagnosticsService
{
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
}
