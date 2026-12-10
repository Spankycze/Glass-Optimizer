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
        MemoryPressureService.TrimHeavyCaches();
        await Task.Delay(200, token);
        CollectForMeasurement();

        state.Process.Refresh();
        long retainedWs = state.Process.WorkingSet64;
        long retainedPrivate = state.Process.PrivateMemorySize64;
        long retainedManaged = GC.GetTotalMemory(false);
        int retainedHandles = state.Process.HandleCount;
        long wsDelta = retainedWs - baselineWs;
        long privateDelta = retainedPrivate - baselinePrivate;
        long managedDelta = retainedManaged - baselineManaged;
        int handleDelta = retainedHandles - baselineHandles;
        double processCpuMs = (state.Process.TotalProcessorTime - baselineCpu).TotalMilliseconds;
        long processAllocatedKb = Math.Max(0L, GC.GetTotalAllocatedBytes(precise: false) - baselineAllocated) / 1024;

        totalSw.Stop();
        var current = new PerformanceBaseline(AppVersionForDiagnostics(), DateTimeOffset.UtcNow, Mb(baselineWs), Mb(state.PeakWs), Mb(retainedWs), Mb(wsDelta), totalSw.ElapsedMilliseconds);
        var comparison = PerformanceBaselineService.CompareAndSave(current);

        LogService.Info("performance",
            $"PERF_COLD networkMs={state.ColdNetwork} storageMs={state.ColdStorage} gpuMs={state.ColdGpu} startupMs={state.ColdStartup} servicesMs={state.ColdServices} defenderMs={state.ColdDefender} debloatMs={state.ColdDebloat} powerMs={state.ColdPower}");
        LogService.Info("performance",
            $"PERF_WARM networkMs={state.WarmNetwork} storageMs={state.WarmStorage} gpuMs={state.WarmGpu} startupMs={state.WarmStartup} servicesMs={state.WarmServices} defenderMs={state.WarmDefender} debloatMs={state.WarmDebloat} powerMs={state.WarmPower} overviewMs={state.OverviewReturnMs}");
        LogService.Info("performance",
            $"PERF_MEMORY baselineWsMB={Mb(baselineWs):0.0} retainedWsMB={Mb(retainedWs):0.0} wsDeltaMB={Mb(wsDelta):0.0} baselinePrivateMB={Mb(baselinePrivate):0.0} retainedPrivateMB={Mb(retainedPrivate):0.0} privateDeltaMB={Mb(privateDelta):0.0} managedDeltaMB={Mb(managedDelta):0.0} handleDelta={handleDelta}");
        LogService.Info("performance",
            $"PERF_SMOKE baselineMB={Mb(baselineWs):0.0} peakMB={Mb(state.PeakWs):0.0} retainedMB={Mb(retainedWs):0.0} deltaMB={Mb(wsDelta):0.0} peakChange={comparison.PeakChangePercent:0.0}% retainedChange={comparison.RetainedChangePercent:0.0}% cpuMs={processCpuMs:0.00} allocatedKB={processAllocatedKb} peakType=section-sampled");

        foreach (var item in new (string Name, long Ms)[]
        {
            ("network", state.ColdNetwork), ("storage", state.ColdStorage), ("gpu", state.ColdGpu), ("startup", state.ColdStartup),
            ("services", state.ColdServices), ("defender", state.ColdDefender), ("debloat", state.ColdDebloat), ("power", state.ColdPower)
        })
        {
            if (item.Ms > 30)
                throw new InvalidOperationException($"Performance smoke: cold {item.Name} {item.Ms} ms exceeded 30 ms UI budget.");
        }

        foreach (var item in new (string Name, long Ms)[]
        {
            ("network", state.WarmNetwork), ("storage", state.WarmStorage), ("gpu", state.WarmGpu), ("startup", state.WarmStartup),
            ("services", state.WarmServices), ("defender", state.WarmDefender), ("debloat", state.WarmDebloat), ("power", state.WarmPower)
        })
        {
            if (item.Ms > 10)
                LogService.Info("performance", $"PERF_BUDGET_WARN warm {item.Name}={item.Ms}ms budget=10ms");
        }

        if (comparison.Regression)
            LogService.Info("performance", "PERF_BASELINE_TREND previous baseline differs materially; current-run leak guards decide pass/fail.");

        if (state.OverviewReturnMs > 20)
            throw new InvalidOperationException($"Performance smoke: Overview return {state.OverviewReturnMs} ms exceeded 20 ms fast-path budget.");
        if (state.PeakWs > 700L * 1024 * 1024)
            throw new InvalidOperationException($"Performance smoke: peak working set {Mb(state.PeakWs):0} MB je příliš vysoký.");
        // First visits intentionally populate persistent WinUI/page caches, so retained
        // private bytes/handles here are high-water telemetry, not a leak verdict.
        // Linear-growth leak enforcement belongs to the repeated navigation soak audit.
        if (privateDelta > 180L * 1024 * 1024)
            throw new InvalidOperationException($"Performance smoke: po prvním cold passu zůstalo extrémních +{Mb(privateDelta):0} MB private bytes.");
    }
}

