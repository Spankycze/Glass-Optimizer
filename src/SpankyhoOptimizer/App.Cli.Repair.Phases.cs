using System;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchRepairCoreAsync(string[] cli)
    {
        if (HasArg(cli, "--process-runner-bench"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
                var samples = new System.Collections.Generic.List<long>(20);
                for (int i = 0; i < 20; i++)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var result = await ProcessRunner.RunAsync(
                        "cmd.exe",
                        "/C echo SPANKY_PROCESS_BENCH",
                        TimeSpan.FromSeconds(5),
                        cts.Token);
                    sw.Stop();
                    if (!result.Success || !result.StdOut.Contains("SPANKY_PROCESS_BENCH", StringComparison.Ordinal))
                        throw new InvalidOperationException("ProcessRunner bench child failed.");
                    samples.Add(sw.ElapsedMilliseconds);
                }

                samples.Sort();
                double median = samples.Count % 2 == 0
                    ? (samples[samples.Count / 2 - 1] + samples[samples.Count / 2]) / 2d
                    : samples[samples.Count / 2];
                long p95 = samples[Math.Min(samples.Count - 1, (int)Math.Ceiling(samples.Count * 0.95) - 1)];
                LogService.Info("process",
                    $"PROCESS_RUNNER_BENCH_OK launches={samples.Count} medianMs={median:0.0} p95Ms={p95} maxMs={samples[^1]}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("process", "PROCESS_RUNNER_BENCH_FAIL", ex);
                Environment.Exit(41);
            }
            return true;
        }

        if (HasArg(cli, "--process-hardening-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
                await ProcessRunner.RunHardeningSmokeAsync(cts.Token);
                LogService.Info("PROCESS_HARDENING_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PROCESS_HARDENING_SMOKE_FAIL", ex); Environment.Exit(68); }
            return true;
        }

        if (HasArg(cli, "--write-ahead-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
                await WriteAheadTransactionService.RunPersistenceSmokeAsync(cts.Token);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("WRITE_AHEAD_TRANSACTION_SMOKE_FAIL", ex); Environment.Exit(69); }
            return true;
        }

        if (HasArg(cli, "--worker-ipc-output-path-smoke"))
        {
            try
            {
                LogService.Info("regression", WorkerIpcSecurity.RunOutputPathSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("WORKER_IPC_OUTPUT_PATH_SMOKE_FAIL", ex); Environment.Exit(130); }
            return true;
        }

        if (HasArg(cli, "--worker-ipc-cleanup-smoke"))
        {
            try
            {
                WorkerClientService.RunIpcCleanupSmoke();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("WORKER_IPC_CLEANUP_SMOKE_FAIL", ex); Environment.Exit(70); }
            return true;
        }

        if (HasArg(cli, "--network-parallel-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
                await NetworkDiagnosticsService.MeasureIndependentConcurrencySmokeAsync(cts.Token);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("NETWORK_PARALLEL_SMOKE_FAIL", ex);
                Environment.Exit(101);
            }
            return true;
        }
        return false;
    }
}

