using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task PerformanceSmokeReportPhaseAsyncPhase(PerformanceSmokeState state, CancellationToken token, Stopwatch totalSw, long baselineWs, long baselinePrivate, long baselineManaged, int baselineHandles, TimeSpan baselineCpu, long baselineAllocated)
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

