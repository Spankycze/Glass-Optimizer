using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class PerformanceSmokeState
    {
        internal System.Diagnostics.Process Process { get; set; } = null!;
        internal long PeakWs { get; set; }
        internal long ColdNetwork { get; set; }
        internal long ColdStorage { get; set; }
        internal long ColdGpu { get; set; }
        internal long ColdStartup { get; set; }
        internal long ColdServices { get; set; }
        internal long ColdDefender { get; set; }
        internal long ColdDebloat { get; set; }
        internal long ColdPower { get; set; }
        internal long WarmNetwork { get; set; }
        internal long WarmStorage { get; set; }
        internal long WarmGpu { get; set; }
        internal long WarmStartup { get; set; }
        internal long WarmServices { get; set; }
        internal long WarmDefender { get; set; }
        internal long WarmDebloat { get; set; }
        internal long WarmPower { get; set; }
        internal long OverviewReturnMs { get; set; }
    }

    private async Task<(PerformanceSmokeState State, long BaselineWs, long BaselinePrivate, long BaselineManaged, int BaselineHandles, TimeSpan BaselineCpu, long BaselineAllocated)> PerformanceSmokeSetupPhaseAsync(CancellationToken token)
    {
        await ShowSectionAsync("overview");
        await Task.Delay(250, token);

        // Warm the full navigation wrapper/state-machine completion path on an unmeasured
        // lightweight section so tiered-JIT promotion is not charged to a measured cold page.
        for (int i = 0; i < 2; i++)
        {
            await ShowSectionAsync("activity");
            await ShowSectionAsync("overview");
        }

        CollectForMeasurement();

        var process = Process.GetCurrentProcess();
        process.Refresh();
        long baselineWs = process.WorkingSet64;
        long baselinePrivate = process.PrivateMemorySize64;
        long baselineManaged = GC.GetTotalMemory(false);
        int baselineHandles = process.HandleCount;
        long peakWs = baselineWs;
        TimeSpan baselineCpu = process.TotalProcessorTime;
        long baselineAllocated = GC.GetTotalAllocatedBytes(precise: false);
        var state = new PerformanceSmokeState { Process = process, PeakWs = baselineWs };
        return (state, baselineWs, baselinePrivate, baselineManaged, baselineHandles, baselineCpu, baselineAllocated);
    }

    private async Task<long> PerformanceSmokeMeasureTrackedAsync(PerformanceSmokeState state, string key)
    {
        long ms = await MeasureSectionAsync(key);
        state.Process.Refresh();
        state.PeakWs = Math.Max(state.PeakWs, state.Process.WorkingSet64);
        return ms;
    }

    private async Task PerformanceSmokeSectionsPhaseAsync(PerformanceSmokeState state, CancellationToken token)
    {
        LogService.Info("performance", "PERF_SMOKE_PHASE cold-network-start");
        state.ColdNetwork = await PerformanceSmokeMeasureTrackedAsync(state, "network");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-network-done ms={state.ColdNetwork}");
        state.ColdStorage = await PerformanceSmokeMeasureTrackedAsync(state, "storage");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-storage-done ms={state.ColdStorage}");
        state.ColdGpu = await PerformanceSmokeMeasureTrackedAsync(state, "gpu");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-gpu-done ms={state.ColdGpu}");
        state.ColdStartup = await PerformanceSmokeMeasureTrackedAsync(state, "startup");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-startup-done ms={state.ColdStartup}");
        _sub = "Služby";
        state.ColdServices = await PerformanceSmokeMeasureTrackedAsync(state, "components");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-services-done ms={state.ColdServices}");
        _sub = null;
        state.ColdDefender = await PerformanceSmokeMeasureTrackedAsync(state, "defender");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-defender-done ms={state.ColdDefender}");
        state.ColdDebloat = await PerformanceSmokeMeasureTrackedAsync(state, "debloat");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-debloat-done ms={state.ColdDebloat}");
        state.ColdPower = await PerformanceSmokeMeasureTrackedAsync(state, "power");
        LogService.Info("performance", $"PERF_SMOKE_PHASE cold-power-done ms={state.ColdPower}");

        state.WarmNetwork = await PerformanceSmokeMeasureTrackedAsync(state, "network");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-network-done ms={state.WarmNetwork}");
        state.WarmStorage = await PerformanceSmokeMeasureTrackedAsync(state, "storage");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-storage-done ms={state.WarmStorage}");
        state.WarmGpu = await PerformanceSmokeMeasureTrackedAsync(state, "gpu");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-gpu-done ms={state.WarmGpu}");
        state.WarmStartup = await PerformanceSmokeMeasureTrackedAsync(state, "startup");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-startup-done ms={state.WarmStartup}");
        _sub = "Služby";
        state.WarmServices = await PerformanceSmokeMeasureTrackedAsync(state, "components");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-services-done ms={state.WarmServices}");
        _sub = null;
        state.WarmDefender = await PerformanceSmokeMeasureTrackedAsync(state, "defender");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-defender-done ms={state.WarmDefender}");
        state.WarmDebloat = await PerformanceSmokeMeasureTrackedAsync(state, "debloat");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-debloat-done ms={state.WarmDebloat}");
        state.WarmPower = await PerformanceSmokeMeasureTrackedAsync(state, "power");
        LogService.Info("performance", $"PERF_SMOKE_PHASE warm-power-done ms={state.WarmPower}");

        state.OverviewReturnMs = await PerformanceSmokeMeasureTrackedAsync(state, "overview");
    }

    private async Task PerformanceSmokeReportPhaseAsync(PerformanceSmokeState state, CancellationToken token, Stopwatch totalSw, long baselineWs, long baselinePrivate, long baselineManaged, int baselineHandles, TimeSpan baselineCpu, long baselineAllocated)
    {
        await PerformanceSmokeReportPhaseAsyncPhase(state, token, totalSw, baselineWs, baselinePrivate, baselineManaged, baselineHandles, baselineCpu, baselineAllocated);
    }
}

