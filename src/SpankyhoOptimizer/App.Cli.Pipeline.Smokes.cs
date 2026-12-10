using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunProcessCallbackSmokeAsync(string[] cli)
    {
            try
            {
                int callbacks = 0;
                var ack = await WorkerClientService.RunStreamingAsync<WorkerAck>("stream-smoke", null, TimeSpan.FromSeconds(15), System.Threading.CancellationToken.None,
                    line => { callbacks++; if (callbacks == 1) throw new InvalidOperationException("Expected callback failure"); },
                    _ => { });
                if (!ack.Ok || callbacks == 0) throw new InvalidOperationException("Callback guard smoke did not receive output.");
                LogService.Info($"PROCESS_CALLBACK_SMOKE_OK callbacks={callbacks}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PROCESS_CALLBACK_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private async Task<bool> RunProcessTimeoutSmokeAsync(string[] cli)
    {
            try
            {
                int baselineProcesses = System.Diagnostics.Process.GetProcessesByName("SpankyhoOptimizer").Count(x => x.Id != Environment.ProcessId);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                bool timedOut = false;
                try
                {
                    await WorkerClientService.RunAsync<WorkerAck>("delay-smoke", null, TimeSpan.FromMilliseconds(450), System.Threading.CancellationToken.None);
                }
                catch (TimeoutException) { timedOut = true; }
                sw.Stop();
                if (!timedOut) throw new InvalidOperationException("Timeout smoke did not time out.");
                if (sw.Elapsed > TimeSpan.FromSeconds(5)) throw new InvalidOperationException($"Timeout cleanup was too slow: {sw.ElapsedMilliseconds}ms.");
                await Task.Delay(250);
                int afterProcesses = System.Diagnostics.Process.GetProcessesByName("SpankyhoOptimizer").Count(x => x.Id != Environment.ProcessId);
                if (afterProcesses > baselineProcesses) throw new InvalidOperationException($"Timeout smoke leaked process(es): before={baselineProcesses}, after={afterProcesses}.");
                LogService.Info($"PROCESS_TIMEOUT_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} before={baselineProcesses} after={afterProcesses}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PROCESS_TIMEOUT_SMOKE_FAIL", ex); Environment.Exit(57); }
            return true;
    }

    private async Task<bool> RunProcessCancelSmokeAsync(string[] cli)
    {
            try
            {
                int baselineProcesses = System.Diagnostics.Process.GetProcessesByName("SpankyhoOptimizer").Count(x => x.Id != Environment.ProcessId);
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMilliseconds(350));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                bool cancelled = false;
                try
                {
                    await WorkerClientService.RunAsync<WorkerAck>("delay-smoke", null, TimeSpan.FromSeconds(15), cts.Token);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) { cancelled = true; }
                sw.Stop();
                if (!cancelled) throw new InvalidOperationException("Cancel smoke did not cancel.");
                if (sw.Elapsed > TimeSpan.FromSeconds(5)) throw new InvalidOperationException($"Cancel cleanup was too slow: {sw.ElapsedMilliseconds}ms.");
                await Task.Delay(250);
                int afterProcesses = System.Diagnostics.Process.GetProcessesByName("SpankyhoOptimizer").Count(x => x.Id != Environment.ProcessId);
                if (afterProcesses > baselineProcesses) throw new InvalidOperationException($"Cancel smoke leaked process(es): before={baselineProcesses}, after={afterProcesses}.");
                LogService.Info($"PROCESS_CANCEL_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} before={baselineProcesses} after={afterProcesses}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PROCESS_CANCEL_SMOKE_FAIL", ex); Environment.Exit(58); }
            return true;
    }

    private async Task<bool> RunCacheCleanupSmokeAsync(string[] cli)
    {
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "SpankyhoCacheSmoke_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(root, "nested"));
                await File.WriteAllBytesAsync(Path.Combine(root, "a.bin"), new byte[32768]);
                await File.WriteAllBytesAsync(Path.Combine(root, "nested", "b.bin"), new byte[16384]);
                var result = await LauncherCacheService.ClearVerifiedAsync(new[] { root });
                if (result.BeforeBytes < 49152 || result.AfterBytes != 0 || result.FailedFiles != 0)
                    throw new InvalidOperationException($"before={result.BeforeBytes} after={result.AfterBytes} failed={result.FailedFiles}");
                try { Directory.Delete(root, true); } catch { }
                LogService.Info($"CACHE_CLEANUP_SMOKE_OK before={result.BeforeBytes} freed={result.FreedBytes} after={result.AfterBytes}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("CACHE_CLEANUP_SMOKE_FAIL", ex); Environment.Exit(50); }
            return true;
    }

    private async Task<bool> RunApplyProfileSmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                string result = await ApplyProfileSmokeService.RunAsync(cts.Token);
                LogService.Info("APPLY_PROFILE_SMOKE_OK | " + result);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("APPLY_PROFILE_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunPreflightWarmSmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                string result = await ApplyProfileSmokeService.RunPreflightWarmAsync(cts.Token);
                LogService.Info("PREFLIGHT_WARM_SMOKE_OK | " + result);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PREFLIGHT_WARM_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunStartupWarmApplySmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                string result = await ApplyProfileSmokeService.RunStartupWarmApplyAsync(cts.Token);
                LogService.Info("STARTUP_WARM_APPLY_SMOKE_OK | " + result);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("STARTUP_WARM_APPLY_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunBcdCacheSmokeAsync(string[] cli)
    {
            try
            {
                BcdEditStateService.Invalidate();
                int before = BcdEditStateService.LoadCountForDiagnostics;
                var pair = await Task.WhenAll(BcdEditStateService.GetCurrentAsync(), BcdEditStateService.GetCurrentAsync());
                int loads = BcdEditStateService.LoadCountForDiagnostics - before;
                if (loads != 1 || !string.Equals(pair[0], pair[1], StringComparison.Ordinal))
                    throw new InvalidOperationException($"BCD cache single-flight failed: loads={loads}");

                BcdEditStateService.ClearMemoryCacheForSmoke();
                int beforePersistent = BcdEditStateService.LoadCountForDiagnostics;
                var persistentSw = System.Diagnostics.Stopwatch.StartNew();
                string persisted = await BcdEditStateService.GetCurrentAsync();
                persistentSw.Stop();
                if (!string.Equals(pair[0], persisted, StringComparison.Ordinal))
                    throw new InvalidOperationException("BCD persistent cache returned a different snapshot.");
                if (BcdEditStateService.LoadCountForDiagnostics != beforePersistent)
                    throw new InvalidOperationException("BCD persistent cache unexpectedly launched bcdedit.exe.");

                LogService.Info($"BCD_CACHE_SMOKE_OK loads={loads} persistentMs={persistentSw.ElapsedMilliseconds} chars={pair[0].Length}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("BCD_CACHE_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunBcdPersistentReadSmokeAsync(string[] cli)
    {
            try
            {
                int before = BcdEditStateService.LoadCountForDiagnostics;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string snapshot = await BcdEditStateService.GetCurrentAsync();
                sw.Stop();
                if (string.IsNullOrWhiteSpace(snapshot))
                    throw new InvalidOperationException("BCD persistent read returned an empty snapshot.");
                if (BcdEditStateService.LoadCountForDiagnostics != before)
                    throw new InvalidOperationException("BCD cross-process persistent cache missed and launched bcdedit.exe.");
                LogService.Info($"BCD_PERSISTENT_PROCESS_SMOKE_OK ms={sw.ElapsedMilliseconds} chars={snapshot.Length}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("BCD_PERSISTENT_PROCESS_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunAtomicApplySmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                string result = await AtomicApplySmokeService.RunAsync(cts.Token);
                LogService.Info("ATOMIC_APPLY_SMOKE_OK | " + result);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("ATOMIC_APPLY_SMOKE_FAIL", ex); Environment.Exit(48); }
            return true;
    }

    private async Task<bool> RunNativePerfSmokeAsync(string[] cli)
    {
            try
            {
                var r = await NativePerformanceSmokeService.RunAsync();
                LogService.Info($"NATIVE_PERF_SMOKE_OK rust={r.RustAvailable} managedPowerUs={r.ManagedPowerUs:0.000} rustPowerUs={r.RustPowerUs:0.000} managedDevicesMs={r.ManagedDevicesMs:0.00} rustDevicesMs={r.RustDevicesMs:0.00} managedCount={r.ManagedDeviceCount} rustCount={r.RustDeviceCount} managedServiceUs={r.ManagedServiceUs:0.000} rustServiceUs={r.RustServiceUs:0.000} preferPower={r.PreferRustPower} preferDevices={r.PreferRustDevices} preferService={r.PreferRustService}");
                Environment.Exit(r.RustAvailable && r.ManagedDeviceCount == r.RustDeviceCount ? 0 : 49);
            }
            catch (Exception ex) { LogService.Error("NATIVE_PERF_SMOKE_FAIL", ex); Environment.Exit(49); }
            return true;
    }

    private async Task<bool> RunUpdateSmokeAsync(string[] cli)
    {
            try
            {
                var check = await AppUpdateService.CheckAsync();
                if (!check.Configured) throw new InvalidOperationException(check.Message);
                // „Žádná novější verze“ je zdravý výsledek, ne selhání: kontrola
                // dorazila na zdroj a porovnala verze. Selhání je jen nenastavený
                // zdroj, nedostupný manifest nebo neúspěšné stažení.
                if (!check.Available || check.Manifest == null)
                {
                    LogService.Info($"UPDATE_SMOKE_OK | newer=false | current={check.CurrentVersion}");
                    Environment.Exit(0);
                    return true;
                }
                string path = await AppUpdateService.DownloadAsync(check.Manifest);
                if (!File.Exists(path)) throw new FileNotFoundException("Stažený installer nebyl nalezen.", path);
                LogService.Info($"UPDATE_SMOKE_OK | version={check.Manifest.Version} | file={Path.GetFileName(path)}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("UPDATE_SMOKE_FAIL", ex); Environment.Exit(44); }
            return true;
    }
}

