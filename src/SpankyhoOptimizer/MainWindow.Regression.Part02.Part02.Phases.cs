using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(string[] Sections, System.Diagnostics.Stopwatch Phase, long InitialWarmMs, long StartupSettleMs, long PrewarmNavMs, long BaselineSettleGcMs)> CriticalLeakWarmPhaseAsync()
    {
        string[] sections = { "debloat", "system", "privacy", "ui", "update", "components", "spicetify" };
        var phase = System.Diagnostics.Stopwatch.StartNew();

        foreach (string section in sections)
        {
            _sub = null;
            await ShowSectionAsync(section);
            EnsureNavigationHealthy(section);
            await Task.Delay(25);
        }
        long initialWarmMs = phase.ElapsedMilliseconds;

        // Critical-leak smoke suppresses delayed build revalidation and all other
        // non-smoke startup background services. A short dispatcher settle is sufficient here.
        await Task.Delay(250);
        long startupSettleMs = phase.ElapsedMilliseconds - initialWarmMs;

        // Mixed cached-page attach/detach has a one-time WinUI/native high-water.
        // Warm the transition graph before taking the retention baseline.
        const int prewarmCycles = 8;
        for (int cycle = 0; cycle < prewarmCycles; cycle++)
        {
            foreach (string section in sections)
            {
                _sub = null;
                await ShowSectionAsync(section);
                EnsureNavigationHealthy(section);
                await Task.Delay(2);
            }
        }
        long prewarmNavMs = phase.ElapsedMilliseconds - initialWarmMs - startupSettleMs;
        await Task.Delay(250);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long baselineSettleGcMs = phase.ElapsedMilliseconds - initialWarmMs - startupSettleMs - prewarmNavMs;
        LogService.Info("perf", $"CRITICAL_MIXED_PREWARM_OK cycles={prewarmCycles} navigations={prewarmCycles * sections.Length}");
        return (sections, phase, initialWarmMs, startupSettleMs, prewarmNavMs, baselineSettleGcMs);
    }

    private async Task CriticalLeakMeasuredPhaseAsync(string[] sections, System.Diagnostics.Stopwatch phase, long initialWarmMs, long startupSettleMs, long prewarmNavMs, long baselineSettleGcMs)
    {
        var baseline = PerformanceTelemetryService.GetSnapshot();
        using var measuredProcess = System.Diagnostics.Process.GetCurrentProcess();
        int peakHandles = baseline.Handles;
        int peakHandleCycle = 0;
        int lastCycleHandles = baseline.Handles;
        string peakSection = "baseline";
        int peakSectionCycle = 0;
        TimeSpan cpuBefore = measuredProcess.TotalProcessorTime;
        int threadsBefore = measuredProcess.Threads.Count;
        int navigations = 0;
        var perSectionIncreases = new int[sections.Length];
        var perSectionNetChange = new int[sections.Length];
        var perSectionLargestIncrease = new int[sections.Length];

        const int measuredCycles = 15;
        for (int cycle = 0; cycle < measuredCycles; cycle++)
        {
            for (int sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
            {
                string section = sections[sectionIndex];
                measuredProcess.Refresh();
                int beforeSectionHandles = measuredProcess.HandleCount;
                _sub = null;
                await ShowSectionAsync(section);
                EnsureNavigationHealthy(section);
                navigations++;
                await Task.Delay(4);
                measuredProcess.Refresh();
                int sectionHandles = measuredProcess.HandleCount;
                int sectionChange = sectionHandles - beforeSectionHandles;
                perSectionNetChange[sectionIndex] += sectionChange;
                if (sectionChange > 0) perSectionIncreases[sectionIndex]++;
                if (sectionChange > perSectionLargestIncrease[sectionIndex]) perSectionLargestIncrease[sectionIndex] = sectionChange;
                if (sectionHandles > peakHandles)
                {
                    peakHandles = sectionHandles;
                    peakSection = section;
                    peakSectionCycle = cycle + 1;
                    peakHandleCycle = cycle + 1;
                }
            }
            measuredProcess.Refresh();
            int sampledHandles = measuredProcess.HandleCount;
            lastCycleHandles = sampledHandles;
            if (sampledHandles > peakHandles)
            {
                peakHandles = sampledHandles;
                peakHandleCycle = cycle + 1;
            }
        }
        for (int sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
            LogService.Info("perf", $"CRITICAL_LEAK_HANDLE_SECTION section={sections[sectionIndex]} positiveTransitions={perSectionIncreases[sectionIndex]} netChange={perSectionNetChange[sectionIndex]} maxSingleIncrease={perSectionLargestIncrease[sectionIndex]}");
        LogService.Info("perf", $"CRITICAL_LEAK_HANDLE_TREND baseline={baseline.Handles} lastCycle={lastCycleHandles} peak={peakHandles} peakCycle={peakHandleCycle} peakSection={peakSection} peakSectionCycle={peakSectionCycle} peakDelta={peakHandles - baseline.Handles}");
        long measuredNavMs = phase.ElapsedMilliseconds - initialWarmMs - startupSettleMs - prewarmNavMs - baselineSettleGcMs;
        measuredProcess.Refresh();
        double cpuMs = (measuredProcess.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        int threadsAfter = measuredProcess.Threads.Count;
        LogService.Info("perf", $"CRITICAL_LEAK_CPU navigations={navigations} cpuMs={cpuMs:F1} cpuMsPerNav={cpuMs / Math.Max(1, navigations):F2} threadsBefore={threadsBefore} threadsAfter={threadsAfter} threadDelta={threadsAfter - threadsBefore}");

        await Task.Delay(350);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long finalSettleGcMs = phase.ElapsedMilliseconds - initialWarmMs - startupSettleMs - prewarmNavMs - baselineSettleGcMs - measuredNavMs;
        LogService.Info("perf", $"CRITICAL_LEAK_PHASE initialWarmMs={initialWarmMs} startupSettleMs={startupSettleMs} prewarmNavMs={prewarmNavMs} baselineSettleGcMs={baselineSettleGcMs} measuredNavMs={measuredNavMs} finalSettleGcMs={finalSettleGcMs} totalMs={phase.ElapsedMilliseconds}");
        var final = PerformanceTelemetryService.GetSnapshot();
        // Repeat a non-GC settle sample to distinguish handles released later by
        // asynchronous Windows/WinUI work from handles retained at test exit.
        await Task.Delay(150);
        measuredProcess.Refresh();
        int afterQuietSettleHandles = measuredProcess.HandleCount;
        LogService.Info("perf", $"CRITICAL_LEAK_HANDLE_RETENTION baseline={baseline.Handles} peak={peakHandles} afterGc={final.Handles} afterQuietSettle={afterQuietSettleHandles} peakDelta={peakHandles - baseline.Handles} retainedDelta={final.Handles - baseline.Handles} quietRetainedDelta={afterQuietSettleHandles - baseline.Handles} releasedFromPeak={peakHandles - final.Handles} peakSection={peakSection} peakCycle={peakSectionCycle}");

        long ws = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateMb = final.PrivateMb - baseline.PrivateMb;
        long managed = final.ManagedMb - baseline.ManagedMb;
        int handles = final.Handles - baseline.Handles;

        LogService.Info("perf", $"CRITICAL_LEAK_AUDIT navigations={navigations} wsDelta={ws}MB privateDelta={privateMb}MB managedDelta={managed}MB handleDelta={handles}");
        // This is a warm, fully materialized, 175-transition retention test, not
        // a cold-start native allocation budget. Repeated verified baselines
        // stay within +/-2 MiB private, +/-1 MiB WS and one handle. Do not
        // tolerate the former 80/96 MiB growth, which could mask an actual leak.
        if (ws > 24 || privateMb > 24 || managed > 8 || handles > 48)
            throw new InvalidOperationException($"Critical leak audit exceeded threshold: nav={navigations} ws={ws}MB private={privateMb}MB managed={managed}MB handles={handles}");

        LogService.Info("perf", "CRITICAL_LEAK_AUDIT_OK");
    }
}

