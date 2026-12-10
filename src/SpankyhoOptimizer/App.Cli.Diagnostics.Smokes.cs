using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private bool RunWindowsDefaultGuardSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", WindowsDefaultGuardService.RunPolicySmoke());
                LogService.Info("regression", WindowsDefaultGuardService.RunJournalContentionSmoke());
                LogService.Info("regression", "DEFAULT_GUARD_TARGETED_SMOKE_OK liveRegistryWrites=0 nicChanges=0");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "DEFAULT_GUARD_TARGETED_SMOKE_FAIL", ex);
                Environment.Exit(157);
            }
            return true;
    }

    private async Task<bool> RunGithubIntegrationSmokeAsync(string[] cli)
    {
            try { await GithubIntegrationSmoke.RunAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("GITHUB_INTEGRATION_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private async Task<bool> RunRefreshGithubSourcesAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
                if (HasArg(cli, "--refresh-github-sources"))
                {
                    string[] ids = cli.Where(x => x.StartsWith("--source=", StringComparison.Ordinal)).Select(x => x[9..]).ToArray();
                    if (ids.Length == 0) ids = new[] { "winutil" };
                    var statuses = await UpstreamSourceUpdateService.UpdateSourcesAsync(ids, cts.Token);
                    await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(LogService.Root, "github-refresh-result.json"),
                        System.Text.Json.JsonSerializer.Serialize(new { statuses, activeWinUtilData = WinUtilServicePolicy.ActiveCommit,
                            nativeWinUtilReview = WinUtilServicePolicy.ReviewedBehaviorCommit })).ConfigureAwait(false);
                    if (statuses.Count == 0 || statuses.Any(x => x.Error != null)) throw new InvalidOperationException("GitHub source/adapter update failed; see github-refresh-result.json");
                }
                else
                {
                    await UpstreamSourceUpdateService.ProbeUpdatesAsync(true, cts.Token);
                    await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(LogService.Root, "github-probe-result.json"),
                        System.Text.Json.JsonSerializer.Serialize(UpstreamSourceUpdateService.ReadCachedStatuses())).ConfigureAwait(false);
                }
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GITHUB_EXPLICIT_REFRESH_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private bool RunTrayGlassSmoke(string[] cli)
    {
            try
            {
                LogService.Info("release-smoke",
                    FanTrayIconService.RunHoverGlassOpacitySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("release-smoke", "TRAY_GLASS_SMOKE_FAIL", ex);
                Environment.Exit(73);
            }
            return true;
    }

    private bool RunTrayRenderCapture(string[] cli)
    {
            try
            {
                string captureDir = System.IO.Path.Combine(AppContext.BaseDirectory,
                    "tray-render-captures");
                LogService.Info("release-smoke",
                    FanTrayIconService.RunHoverGdiResourceSmoke(captureDir) +
                    " folder=" + captureDir);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("release-smoke", "TRAY_RENDER_CAPTURE_FAIL", ex);
                Environment.Exit(72);
            }
            return true;
    }

    private bool RunReleaseServicePolicySmoke(string[] cli)
    {
            // Pure synthetic policy checks; never invoke the stateful full
            // service smoke when only isolated release validation is wanted.
            Environment.Exit(RunReadOnlyServicePolicySmoke());
            return true;
    }

    private async Task<bool> RunReleaseServiceSmokeAsync(string[] cli)
    {
            int code = await RunReleaseServiceSmokeBundleAsync();
            Environment.Exit(code);
            return true;
    }

    private bool RunCrashloopGuardSmoke(string[] cli)
    {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _ = CrashLoopGuardService.BeginStartup(AppVersion);
                long firstBeginMs = sw.ElapsedMilliseconds;
                sw.Restart();
                CrashLoopGuardService.CompleteStartup(AppVersion);
                long firstCompleteMs = sw.ElapsedMilliseconds;

                sw.Restart();
                _ = CrashLoopGuardService.BeginStartup(AppVersion);
                long hotBeginMs = sw.ElapsedMilliseconds;
                sw.Restart();
                CrashLoopGuardService.CompleteStartup(AppVersion);
                long hotCompleteMs = sw.ElapsedMilliseconds;

                LogService.Info(
                    $"CRASHLOOP_GUARD_SMOKE_OK firstBeginMs={firstBeginMs} firstCompleteMs={firstCompleteMs} hotBeginMs={hotBeginMs} hotCompleteMs={hotCompleteMs}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("CRASHLOOP_GUARD_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
    }

    private bool RunCrashDumpSmoke(string[] cli)
    {
            string? dump = CrashDumpService.TryWrite("smoke");
            if (string.IsNullOrWhiteSpace(dump) || !File.Exists(dump) || new FileInfo(dump).Length < 4096)
            {
                LogService.Error("CRASH_DUMP_SMOKE_FAIL");
                Environment.Exit(53);
                return true;
            }
            long bytes = new FileInfo(dump).Length;
            try { File.Delete(dump); } catch { }
            // A report written from a catch block must carry the reason, not
            // only machine state; the fault here is an in-process object.
            string? faulted = CrashDumpService.TryWrite(
                "smoke-fault", new InvalidOperationException("synthetic crash reason"));
            bool faultRecorded = !string.IsNullOrWhiteSpace(faulted)
                && File.Exists(faulted)
                && File.ReadAllText(faulted).Contains("synthetic crash reason");
            try { if (faulted != null) File.Delete(faulted); } catch { }
            if (!faultRecorded)
            {
                LogService.Error("CRASH_DUMP_SMOKE_FAIL", "diagnostic report omitted the fault");
                Environment.Exit(53);
                return true;
            }
            LogService.Info($"CRASH_DUMP_SMOKE_OK bytes={bytes} faultRecorded=true");
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunHardwareIdentitySmokeAsync(string[] cli)
    {
            try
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
            catch (Exception ex) { LogService.Error("HARDWARE_IDENTITY_SMOKE_FAIL", ex); Environment.Exit(65); }
            return true;
    }
}

