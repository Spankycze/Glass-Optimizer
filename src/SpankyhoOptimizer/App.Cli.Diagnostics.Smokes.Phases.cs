using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task RunHardwareIdentitySmokePhaseAsync()
    {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var fresh = await SystemInfoService.GetSnapshotAsync(forceRefresh: true);
                long freshMs = sw.ElapsedMilliseconds;
                sw.Restart();
                var cached = await SystemInfoService.GetSnapshotAsync(forceRefresh: false);
                long cachedMs = sw.ElapsedMilliseconds;

                if (string.IsNullOrWhiteSpace(fresh.Cpu) || fresh.Cpu.Contains("neuvedeno", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("CPU identity is missing.");
                if (string.IsNullOrWhiteSpace(fresh.Motherboard) || fresh.Motherboard.Contains("neuvedena", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Motherboard identity is missing.");
                if (string.IsNullOrWhiteSpace(fresh.RamHardware) || fresh.RamHardware.Contains("neuveden", StringComparison.OrdinalIgnoreCase) ||
                    !fresh.RamHardware.Contains("GB", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("RAM hardware identity is missing.");
                if (!string.Equals(fresh.Cpu, cached.Cpu, StringComparison.Ordinal) ||
                    !string.Equals(fresh.Motherboard, cached.Motherboard, StringComparison.Ordinal) ||
                    !string.Equals(fresh.RamHardware, cached.RamHardware, StringComparison.Ordinal))
                    throw new InvalidOperationException("Hardware identity cache mismatch.");
                if (cachedMs > 20)
                    throw new InvalidOperationException($"Hardware identity cached lookup is too slow: {cachedMs} ms.");

                // Measure the hot cached-snapshot request in isolation, avoiding UI startup costs.
                var cachedTask = SystemInfoService.GetSnapshotAsync();
                if (!ReferenceEquals(cachedTask, HardwareSnapshotService.GetOverviewAsync()))
                    throw new InvalidOperationException("Overview cached wrapper allocates or replaces the completed Task.");
                for (int i = 0; i < 100; i++)
                    _ = HardwareSnapshotService.GetOverviewAsync(); // Exclude JIT warmup
                // No additional async wrapper work for concurrent cached users.
                var readerTasks = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
                {
                    for (int i = 0; i < 1000; i++)
                        if (!ReferenceEquals(cachedTask, HardwareSnapshotService.GetOverviewAsync()))
                            throw new InvalidOperationException("Concurrent overview task publication was inconsistent.");
                })).ToArray();
                await Task.WhenAll(readerTasks);
                // Tiered compilation charges one-time runtime work to the measuring thread, so
                // identity is asserted in both windows and only the settled window must be silent.
                long MeasureWrapperWindow()
                {
                    long windowBefore = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 10000; i++)
                        if (!ReferenceEquals(cachedTask, HardwareSnapshotService.GetOverviewAsync()))
                            throw new InvalidOperationException("Overview cached wrapper lost snapshot task identity.");
                    return GC.GetAllocatedBytesForCurrentThread() - windowBefore;
                }
                long wrapperSettleBytes = MeasureWrapperWindow();
                long wrapperStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                long wrapperBytes = MeasureWrapperWindow();
                double wrapperMs = System.Diagnostics.Stopwatch.GetElapsedTime(wrapperStarted).TotalMilliseconds;
                if (wrapperBytes > 0)
                    throw new InvalidOperationException($"Cached overview wrapper allocated {wrapperBytes} bytes across 10000 settled requests (settle window {wrapperSettleBytes} bytes).");
                LogService.Info($"OVERVIEW_TASK_WRAPPER_CACHE_SMOKE_OK iterations=10000 ms={wrapperMs:F3} allocatedBytes={wrapperBytes} settleBytes={wrapperSettleBytes}");
                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var cacheBench = System.Diagnostics.Stopwatch.StartNew();
                // Keep this loop free of exception construction on the successful path.
                for (int i = 0; i < 10000; i++)
                {
                    if (!ReferenceEquals(cachedTask, SystemInfoService.GetSnapshotAsync()))
                        throw new InvalidOperationException("Cached overview snapshot creates a new Task.");
                }
                cacheBench.Stop();
                long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                // Control probes separate snapshot-cache overhead from the clock and task caller.
                long clockStart = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) _ = DateTime.UtcNow;
                long clockBytes = GC.GetAllocatedBytesForCurrentThread() - clockStart;
                long directStart = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++)
                    if (SystemInfoService.TryGetFreshSnapshot() is null)
                        throw new InvalidOperationException("Overview snapshot cache expired unexpectedly.");
                long directBytes = GC.GetAllocatedBytesForCurrentThread() - directStart;
                long lockBaselineStart = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++)
                    _ = SystemInfoService.GetSnapshotAsync(forceRefresh: false);
                long cacheOnlyBytes = GC.GetAllocatedBytesForCurrentThread() - lockBaselineStart;
                LogService.Info($"OVERVIEW_CACHE_BENCH_CONTROL_OK iterations=10000 cacheOnlyBytes={cacheOnlyBytes} perCall={cacheOnlyBytes / 10000d:F3}");
                LogService.Info($"OVERVIEW_CACHE_BENCH_OK iterations=10000 totalMs={cacheBench.Elapsed.TotalMilliseconds:F2} allocatedBytes={allocatedBytes} bytesPerCall={allocatedBytes / 10000d:F3} clockBytes={clockBytes} directCacheBytes={directBytes}");

                LogService.Info($"HARDWARE_IDENTITY_SMOKE_OK freshMs={freshMs} cachedMs={cachedMs} cpu={fresh.Cpu} board={fresh.Motherboard} ram={fresh.RamHardware}");
                Environment.Exit(0);
    }
}

