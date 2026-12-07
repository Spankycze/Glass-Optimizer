using System;
using System.Collections.Generic;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record MemoryStateSnapshot(
    bool CompressionEnabled,
    bool? AutomaticManagedPagefile,
    string PagefileSummary,
    int LargeSystemCache,
    int Win32PrioritySeparation,
    double TotalRamGb,
    double AvailableRamGb);

public static class MemoryStateService
{
    private static readonly MemorySnapshotRefreshGate<MemoryStateSnapshot> Cache =
        new(TimeSpan.FromSeconds(10));

    public static Task<MemoryStateSnapshot> ReadAsync(CancellationToken token = default) =>
        Cache.ReadAsync(ReadCoreAsync, token);

    public static MemoryStateSnapshot? TryGetFreshSnapshot() => Cache.TryGetFreshSnapshot();

    private static async Task<MemoryStateSnapshot> ReadCoreAsync()
    {
        bool compression = (await WindowsActions.GetMemoryCompressionAsync(CancellationToken.None)
            .ConfigureAwait(false)).Contains("True", StringComparison.OrdinalIgnoreCase);
        return await Task.Run(() => ReadNative(compression, CancellationToken.None))
            .ConfigureAwait(false);
    }

    public static void Invalidate() => Cache.Invalidate();
    private static MemoryStateSnapshot ReadNative(bool compression, CancellationToken token)
    {
        bool? autoPagefile = null;
        bool nativeMemoryState = RustNativeCore.TryReadMemoryManagementSnapshot(
            out int largeSystemCache, out _, out int priority, out bool? nativeAutoPagefile,
            out ulong totalBytes, out ulong availableBytes, out _);
        if (!nativeMemoryState)
        {
            nativeMemoryState = RustNativeCore.TryReadMemoryState(
                out largeSystemCache, out priority, out nativeAutoPagefile,
                out totalBytes, out availableBytes);
        }
        if (nativeMemoryState) autoPagefile = nativeAutoPagefile;
        double totalGb = nativeMemoryState ? totalBytes / 1073741824d : 0;
        double availableGb = nativeMemoryState ? availableBytes / 1073741824d : 0;
        var pagefiles = new List<string>();

        token.ThrowIfCancellationRequested();
        if (RustNativeCore.TryReadPagefileUsage(out string nativePagefileSummary) &&
            !string.IsNullOrWhiteSpace(nativePagefileSummary))
            pagefiles.AddRange(nativePagefileSummary.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        string pagefileSummary = pagefiles.Count == 0
            ? (autoPagefile == true ? "System managed" : autoPagefile == false ? "Manual / disabled" : "Nezjištěno")
            : string.Join(" • ", pagefiles);
        return new MemoryStateSnapshot(compression, autoPagefile, pagefileSummary,
            largeSystemCache, priority, totalGb, availableGb);
    }

    internal static async Task RunWarmFirstPaintSmokeAsync()
    {
        Invalidate();
        if (TryGetFreshSnapshot() != null)
            throw new InvalidOperationException("Memory first-paint cache survived invalidation.");
        var first = await ReadAsync().ConfigureAwait(false);
        if (!ReferenceEquals(first, TryGetFreshSnapshot()))
            throw new InvalidOperationException("Warm memory first-paint snapshot not published.");
        var second = await ReadAsync().ConfigureAwait(false);
        if (!ReferenceEquals(first, second))
            throw new InvalidOperationException("Warm memory first-paint returned different cached data.");
        Invalidate();
        if (TryGetFreshSnapshot() != null)
            throw new InvalidOperationException("Stale memory first-paint exposed after invalidation.");
        LogService.Info("memory",
            "MEMORY_WARM_FIRST_PAINT_SMOKE_OK coldLoading=true warmSnapshot=true staleInvalidation=true");
    }

    // Read-only benchmark of the complete registry/WMI/native state provider,
    // excluding the separately cached MMAgent compression query.
    internal static string RunSnapshotReadBenchmark()
    {
        const int runs = 4;
        var times = new double[runs];
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        if (!RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan cpuStart))
            throw new InvalidOperationException("NativeCore process CPU counter is unavailable.");
        for (int i = 0; i < runs; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var result = ReadNative(compression: false, CancellationToken.None);
            sw.Stop();
            if (result.TotalRamGb <= 0 || result.AvailableRamGb < 0 ||
                result.AvailableRamGb > result.TotalRamGb * 1.05)
                throw new InvalidOperationException("Memory-state provider returned invalid physical memory totals.");
            times[i] = sw.Elapsed.TotalMilliseconds;
        }
        if (!RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan cpuEnd))
            throw new InvalidOperationException("NativeCore process CPU counter is unavailable.");
        Array.Sort(times);
        return $"MEMORY_STATE_READ_BENCH_OK runs={runs} medianMs={(times[1] + times[2]) / 2:F2}" +
            $" minMs={times[0]:F2} maxMs={times[^1]:F2}" +
            $" allocatedBytes={GC.GetAllocatedBytesForCurrentThread() - allocatedBefore}" +
            $" cpuMs={(cpuEnd - cpuStart).TotalMilliseconds:F2} readOnly=true";
    }

    public static async Task<MemoryStateSnapshot> ApplyRecommendedAsync(CancellationToken token = default)
    {
        var before = await ReadAsync(token).ConfigureAwait(false);
        bool compressionChanged = false;
        bool pagefileChanged = false;
        bool cacheChanged = false;

        try
        {
            if (!before.CompressionEnabled)
            {
                await WindowsActions.SetMemoryCompressionAsync(true, token).ConfigureAwait(false);
                compressionChanged = true;
            }

            if (before.AutomaticManagedPagefile == false)
            {
                await Task.Run(() => SetAutomaticManagedPagefile(true), token).ConfigureAwait(false);
                pagefileChanged = true;
            }

            if (before.LargeSystemCache != 0)
            {
                await Task.Run(() => SetLargeSystemCache(0), token).ConfigureAwait(false);
                cacheChanged = true;
            }

            Invalidate();
            var after = await ReadAsync(token).ConfigureAwait(false);
            if (!after.CompressionEnabled)
                throw new InvalidOperationException("Memory Compression read-back nepotvrdil ON.");
            if (before.AutomaticManagedPagefile == false && after.AutomaticManagedPagefile != true)
                throw new InvalidOperationException("Pagefile read-back nepotvrdil System managed.");
            if (after.LargeSystemCache != 0)
                throw new InvalidOperationException("LargeSystemCache read-back nepotvrdil hodnotu 0.");

            LogService.Info("memory",
                $"MEMORY_RECOMMENDED_OK compression={after.CompressionEnabled} pagefile={after.AutomaticManagedPagefile} largeSystemCache={after.LargeSystemCache}");
            return after;
        }
        catch
        {
            try
            {
                if (cacheChanged) await Task.Run(() => SetLargeSystemCache(before.LargeSystemCache), CancellationToken.None).ConfigureAwait(false);
                if (pagefileChanged && before.AutomaticManagedPagefile.HasValue)
                    await Task.Run(() => SetAutomaticManagedPagefile(before.AutomaticManagedPagefile.Value), CancellationToken.None).ConfigureAwait(false);
                if (compressionChanged)
                    await WindowsActions.SetMemoryCompressionAsync(before.CompressionEnabled, CancellationToken.None).ConfigureAwait(false);
                Invalidate();
            }
            catch (Exception rollbackEx)
            {
                LogService.Error("memory", "Memory Recommended rollback failed", rollbackEx);
            }
            throw;
        }
    }

    private static void SetAutomaticManagedPagefile(bool enabled)
    {
        var options = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = false };
        using var q = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\CIMV2"),
            new ObjectQuery("SELECT * FROM Win32_ComputerSystem"), options);
        using var results = q.Get();
        foreach (ManagementObject x in results)
        {
            try
            {
                x["AutomaticManagedPagefile"] = enabled;
                x.Put();
                return;
            }
            finally { x.Dispose(); }
        }
        throw new InvalidOperationException("Win32_ComputerSystem není dostupný pro změnu pagefile režimu.");
    }

    private static void SetLargeSystemCache(int value)
    {
        if (RustNativeCore.TrySetLargeSystemCache(value, out int outcome, out int readback, out _))
        {
            if (outcome == 1) return;
            if (outcome == 2)
                throw new InvalidOperationException($"LargeSystemCache read-back={readback}, požadováno={value}.");
        }
        using var key = Registry.LocalMachine.CreateSubKey(
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", true)
            ?? throw new InvalidOperationException("Memory Management registry není dostupný.");
        key.SetValue("LargeSystemCache", value, RegistryValueKind.DWord);
        int readBack = Convert.ToInt32(key.GetValue("LargeSystemCache", -1));
        if (readBack != value)
            throw new InvalidOperationException($"LargeSystemCache read-back={readBack}, požadováno={value}.");
    }

}
