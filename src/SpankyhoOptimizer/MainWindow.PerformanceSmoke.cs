using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    public async Task RunPerformanceSmokeAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = cts.Token;
        var totalSw = Stopwatch.StartNew();
        var (state, baselineWs, baselinePrivate, baselineManaged, baselineHandles, baselineCpu, baselineAllocated) = await PerformanceSmokeSetupPhaseAsync(token);
        using var processOwner = state.Process;
        await PerformanceSmokeSectionsPhaseAsync(state, token);
        await PerformanceSmokeReportPhaseAsync(state, token, totalSw, baselineWs, baselinePrivate, baselineManaged, baselineHandles, baselineCpu, baselineAllocated);
    }

    internal async Task RunTraceWorkloadAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        foreach (string key in new[] { "overview", "network", "storage", "gpu", "startup", "components", "defender", "debloat", "power" })
        {
            if (key == "components") _sub = "Služby";
            await ShowSectionAsync(key);
            await Task.Delay(40, cts.Token);
        }
        await ShowSectionAsync("overview");
        await Task.Delay(250, cts.Token);
        LogService.Info("performance", "PERF_TRACE_WORKLOAD_OK");
    }

    public async Task RunIdleCpuAuditAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = cts.Token;
        var process = Process.GetCurrentProcess();

        async Task<double> MeasureCpuAsync(int milliseconds)
        {
            process.Refresh();
            double start = process.TotalProcessorTime.TotalMilliseconds;
            await Task.Delay(milliseconds, token);
            process.Refresh();
            return process.TotalProcessorTime.TotalMilliseconds - start;
        }

        await ShowSectionAsync("overview");
        await Task.Delay(3500, token);

        // Separate the one-time PDH cold start from recurring idle CPU cost.
        _liveMetricsDiagnosticSuppressSlow = true;
        var coldGpuSw = Stopwatch.StartNew();
        _ = ReadGpuUsage();
        coldGpuSw.Stop();
        long coldGpuInitMs = coldGpuSw.ElapsedMilliseconds;
        await Task.Delay(500, token);

        // Let post-startup background jobs (hardware monitor/build revalidation) finish
        // before A/B windows, otherwise the first window compares startup work with idle.
        await Task.Delay(4500, token);

        _liveMetricsDiagnosticSuppressSlow = false;
        _liveMetricsDiagnosticSuppressUi = false;
        double fullMs = await MeasureCpuAsync(10000);

        _liveMetricsDiagnosticSuppressSlow = true;
        await Task.Delay(500, token);
        double noSlowMs = await MeasureCpuAsync(10000);

        _liveMetricsDiagnosticSuppressUi = true;
        await Task.Delay(500, token);
        double samplingOnlyMs = await MeasureCpuAsync(10000);

        if (_liveMetricsCts != null)
            await _liveMetricsCts.CancelAsync();
        await Task.Delay(500, token);
        double pausedMs = await MeasureCpuAsync(10000);

        await ShowSectionAsync("settings");
        await Task.Delay(500, token);
        double staticPagePausedMs = await MeasureCpuAsync(10000);

        _liveMetricsDiagnosticSuppressSlow = false;
        _liveMetricsDiagnosticSuppressUi = false;

        LogService.Info("performance",
            $"IDLE_CPU_AB_AUDIT coldGpuInitMs={coldGpuInitMs} full10sMs={fullMs:F1} noSlow10sMs={noSlowMs:F1} samplingOnly10sMs={samplingOnlyMs:F1} paused10sMs={pausedMs:F1} staticPagePaused10sMs={staticPagePausedMs:F1} slowCostMs={(fullMs - noSlowMs):F1} uiCostMs={(noSlowMs - samplingOnlyMs):F1} samplingCostMs={(samplingOnlyMs - pausedMs):F1} overviewVisualCostMs={(pausedMs - staticPagePausedMs):F1}");

        // Runtime footprint regression: after a complete active telemetry cycle,
        // a valid native NVAPI reading must not silently load the much larger
        // NVML library. This runs ONLY in --idle-cpu-smoke, never in normal UI.
        double? nativeLoad = GpuNvapiUsageService.TryRead();
        double? nativeTemp = GpuNvapiUsageService.TryReadTemperature();
        process.Refresh();
        bool nvmlLoaded = false;
        int moduleCount = 0;
        foreach (ProcessModule module in process.Modules)
        {
            moduleCount++;
            if (module.ModuleName.Equals("nvml.dll", StringComparison.OrdinalIgnoreCase))
                nvmlLoaded = true;
        }
        LogService.Info("performance",
            $"GPU_NVAPI_RUNTIME_FOOTPRINT load={nativeLoad?.ToString("F1") ?? "NA"} " +
            $"tempC={nativeTemp?.ToString("F1") ?? "NA"} nvmlLoaded={nvmlLoaded} " +
            $"moduleCount={moduleCount} privateMiB={process.PrivateMemorySize64 / 1048576d:F2}");
        // A different GPU can correctly fall back to NVML. Enforce this
        // only if BOTH NVIDIA native readings are supported and valid.
        if (nativeLoad.HasValue && nativeTemp.HasValue && nvmlLoaded)
            throw new InvalidOperationException(
                "NVAPI readings succeeded but costly NVML unexpectedly loaded during idle.");
        // The CLI smoke terminates the process immediately after this method
        // returns; allow the existing asynchronous log writer to flush evidence.
        await Task.Delay(600, token);
    }

    private async Task<long> MeasureSectionAsync(string key)
    {
        // Let low-priority work from the previous section drain before timing the next
        // section. Rapid-navigation contention is covered separately by the navigation
        // soak; this metric is intentionally the isolated foreground render budget.
        await Task.Delay(20);
        var sw = Stopwatch.StartNew();
        await ShowSectionAsync(key);
        sw.Stop();
        return sw.ElapsedMilliseconds;
    }

    private static void CollectForMeasurement()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static double Mb(long bytes) => bytes / 1048576d;
    private static string AppVersionForDiagnostics() => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown";
}
