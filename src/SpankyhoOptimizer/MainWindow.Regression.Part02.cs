using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    public async Task RunNavigation500SoakAuditAsync()
    {
        async Task WaitForHandlePlateauAsync(string phase)
        {
            int last = -1;
            int stableSamples = 0;
            int samples = 0;
            for (; samples < 50; samples++)
            {
                await Task.Delay(100);
                int current = PerformanceTelemetryService.GetSnapshot().Handles;
                if (last >= 0 && Math.Abs(current - last) <= 2)
                    stableSamples++;
                else
                    stableSamples = 0;
                last = current;
                if (stableSamples >= 4)
                    break;
            }
            LogService.Info("perf", $"NAV500_HANDLE_PLATEAU phase={phase} handles={last} samples={samples + 1} stable={stableSamples}");
        }

        string[] sections = { "debloat", "system", "privacy", "ui", "update", "components", "spicetify", "gpu" };
        foreach (string section in sections)
        {
            _sub = null;
            await ShowSectionAsync(section);
            EnsureNavigationHealthy(section);
            await Task.Delay(15);
        }
        // Normalize the retention baseline to the same fully-materialized System page
        // used at the end of the soak. Otherwise deferred System groups created after
        // the final navigation look like leaked native handles even though they are
        // simply the active page's expected WinUI/composition resources.
        _sub = null;
        await ShowSectionAsync("system");
        EnsureNavigationHealthy("system");
        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        await WaitForHandlePlateauAsync("baseline");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await WaitForHandlePlateauAsync("baseline-post-gc");
        var baseline = PerformanceTelemetryService.GetSnapshot();
        var navigationTimings = sections.ToDictionary(x => x, _ => new System.Collections.Generic.List<double>(50), StringComparer.OrdinalIgnoreCase);
        var navigationHandleDelta = sections.ToDictionary(x => x, _ => 0L, StringComparer.OrdinalIgnoreCase);
        int navigations = 0;
        for (int cycle = 0; cycle < 50; cycle++)
        {
            foreach (string section in sections)
            {
                _sub = null;
                int handlesBefore = PerformanceTelemetryService.GetSnapshot().Handles;
                var navSw = System.Diagnostics.Stopwatch.StartNew();
                await ShowSectionAsync(section);
                navSw.Stop();
                navigationTimings[section].Add(navSw.Elapsed.TotalMilliseconds);
                EnsureNavigationHealthy(section);
                navigations++;
                // Yield once so deferred work scheduled by this transition can be attributed
                // to the target section in this diagnostics-only audit.
                await Task.Yield();
                int handlesAfter = PerformanceTelemetryService.GetSnapshot().Handles;
                navigationHandleDelta[section] += handlesAfter - handlesBefore;
            }
            if ((cycle + 1) % 10 == 0)
            {
                var checkpoint = PerformanceTelemetryService.GetSnapshot();
                LogService.Info("perf", $"NAV500_CHECK navigations={navigations} wsDelta={checkpoint.WorkingSetMb - baseline.WorkingSetMb}MB privateDelta={checkpoint.PrivateMb - baseline.PrivateMb}MB managedDelta={checkpoint.ManagedMb - baseline.ManagedMb}MB handleDelta={checkpoint.Handles - baseline.Handles}");
            }
        }
        foreach (var pair in navigationTimings)
        {
            double[] ordered = pair.Value.OrderBy(x => x).ToArray();
            if (ordered.Length == 0) continue;
            double avg = ordered.Average();
            double p95 = ordered[Math.Min(ordered.Length - 1, (int)Math.Floor((ordered.Length - 1) * 0.95))];
            LogService.Info("perf", $"NAV500_SECTION section={pair.Key} avgMs={avg:F2} p95Ms={p95:F2} maxMs={ordered[^1]:F2} n={ordered.Length} handleDeltaSum={navigationHandleDelta[pair.Key]}");
        }
        // Normalize the active page before the retention snapshot. The measured loop ends on GPU,
        // whose active WinUI/composition resources are not a navigation leak and would skew handle delta.
        _sub = null;
        await ShowSectionAsync("system");
        EnsureNavigationHealthy("system");
        var beforeFinalSettle = PerformanceTelemetryService.GetSnapshot();
        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        await WaitForHandlePlateauAsync("final");
        var afterFinalSettle = PerformanceTelemetryService.GetSnapshot();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await WaitForHandlePlateauAsync("final-post-gc");
        var final = PerformanceTelemetryService.GetSnapshot();
        // Repeat the collection without additional navigation. An increase
        // confined to the first post-GC phase should not be misclassified as
        // a per-navigation resource leak.
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await WaitForHandlePlateauAsync("final-second-gc");
        var secondGc = PerformanceTelemetryService.GetSnapshot();
        LogService.Info("perf", $"NAV500_GC_REPEAT firstDelta={final.Handles - baseline.Handles} secondDelta={secondGc.Handles - baseline.Handles} extraHandles={secondGc.Handles - final.Handles}");
        LogService.Info("perf", $"NAV500_RETENTION_PHASE beforeSettleHandles={beforeFinalSettle.Handles - baseline.Handles} afterSettleHandles={afterFinalSettle.Handles - baseline.Handles} afterGcHandles={final.Handles - baseline.Handles}");
        long ws = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateMb = final.PrivateMb - baseline.PrivateMb;
        long managed = final.ManagedMb - baseline.ManagedMb;
        int handles = final.Handles - baseline.Handles;
        LogService.Info("perf", $"NAV500_AUDIT navigations={navigations} wsDelta={ws}MB privateDelta={privateMb}MB managedDelta={managed}MB handleDelta={handles}");
        if (ws > 96 || privateMb > 128 || managed > 48 || handles > 300)
            throw new InvalidOperationException($"500-navigation soak exceeded threshold: ws={ws}MB private={privateMb}MB managed={managed}MB handles={handles}");
        LogService.Info("perf", "NAV500_AUDIT_OK");
    }

    public async Task RunNavigationTailLatencySmokeAsync()
    {
        const int navCycles = 20;
        var overviewTimes = new System.Collections.Generic.List<double>(navCycles);
        var powerTimes = new System.Collections.Generic.List<double>(navCycles);

        for (int i = 0; i < 3; i++)
        {
            await ShowSectionAsync("overview");
            await ShowSectionAsync("power");
        }

        using var navigationProcess = System.Diagnostics.Process.GetCurrentProcess();
        long managedBefore = GC.GetTotalAllocatedBytes(precise: false);
        TimeSpan cpuBefore = navigationProcess.TotalProcessorTime;
        long privateBefore = navigationProcess.PrivateMemorySize64;
        long workingBefore = navigationProcess.WorkingSet64;
        int handlesBefore = navigationProcess.HandleCount;
        int threadsBefore = navigationProcess.Threads.Count;
        var navigationBatch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < navCycles; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await ShowSectionAsync("overview");
            sw.Stop();
            overviewTimes.Add(sw.Elapsed.TotalMilliseconds);

            sw.Restart();
            await ShowSectionAsync("power");
            sw.Stop();
            powerTimes.Add(sw.Elapsed.TotalMilliseconds);
            await Task.Yield();
        }
        navigationBatch.Stop();
        navigationProcess.Refresh();
        long privateDelta = navigationProcess.PrivateMemorySize64 - privateBefore;
        long workingDelta = navigationProcess.WorkingSet64 - workingBefore;
        int handleDelta = navigationProcess.HandleCount - handlesBefore;
        int threadDelta = navigationProcess.Threads.Count - threadsBefore;
        LogService.Info("perf", $"NAV_PROCESS_DELTA_OK privateKiB={privateDelta / 1024d:F1} workingKiB={workingDelta / 1024d:F1} handlesDelta={handleDelta} threadsDelta={threadDelta}");
        long managedBytes = Math.Max(0, GC.GetTotalAllocatedBytes(precise: false) - managedBefore);
        double processorMs = Math.Max(0, (navigationProcess.TotalProcessorTime - cpuBefore).TotalMilliseconds);
        int transitions = navCycles * 2;
        LogService.Info("perf", $"NAV_RESOURCE_SMOKE_OK transitions={transitions} elapsedMs={navigationBatch.ElapsedMilliseconds} processCpuMs={processorMs:F1} managedAllocatedKiB={managedBytes / 1024d:F1} approxCpuMsPerTransition={processorMs / transitions:F2} approxAllocatedKiBPerTransition={managedBytes / (1024d * transitions):F2}");

        static (double Avg, double P95, double Max) Stats(System.Collections.Generic.List<double> values)
        {
            double[] ordered = values.OrderBy(x => x).ToArray();
            return (ordered.Average(),
                ordered[Math.Min(ordered.Length - 1, (int)Math.Floor((ordered.Length - 1) * 0.95))],
                ordered[^1]);
        }

        // Navigation no longer re-resets all 21 persistent sidebar visuals on each click.
        // Check them after repeated real section changes, not only at initial construction.
        foreach (var button in _categoryButtons.Values)
        {
            if (!button.IsLoaded) continue;
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(button);
            var scale = visual.Scale;
            if (Math.Abs(visual.Opacity - 1f) > 0.005f ||
                Math.Abs(scale.X - 1f) > 0.005f ||
                Math.Abs(scale.Y - 1f) > 0.005f)
                throw new InvalidOperationException("Sidebar composition motion state persisted after navigation.");
        }
        LogService.Info("perf", $"NAV_SIDEBAR_MOTION_STABLE_OK buttons={_categoryButtons.Count}");
        var ov = Stats(overviewTimes);
        var pw = Stats(powerTimes);
        LogService.Info("perf", $"NAV_TAIL_SMOKE_OK overviewAvgMs={ov.Avg:F2} overviewP95Ms={ov.P95:F2} overviewMaxMs={ov.Max:F2} powerAvgMs={pw.Avg:F2} powerP95Ms={pw.P95:F2} powerMaxMs={pw.Max:F2}");

        if (pw.P95 > 120 || pw.Max > 250)
            throw new InvalidOperationException($"Power navigation tail regression: p95={pw.P95}ms max={pw.Max}ms.");
    }

    public async Task RunSingleSectionSoakAuditAsync(string section)
    {
        for (int warm = 0; warm < 5; warm++)
        {
            await ShowSectionAsync(section);
            EnsureNavigationHealthy(section);
            await Task.Delay(40);
        }
        // Single-section soak must baseline after all delayed startup work (including
        // hardware monitor start and Windows build revalidation) has settled.
        await Task.Delay(6500);

        // Power's same-section no-op path has a one-time WinUI/native high-water warm-up.
        // Warm that path before the retention baseline so the audit measures repeated navigation,
        // not first-touch/JIT/native wrapper allocation.
        if (string.Equals(section, "power", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < 500; i++)
                await ShowSectionAsync(section);
            LogService.Info("perf", "POWER_FASTPATH_PREWARM_OK calls=500");
        }

        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var baseline = PerformanceTelemetryService.GetSnapshot();
        int baselineNavigationGeneration = _navigationGeneration;
        if (string.Equals(section, "ui", StringComparison.OrdinalIgnoreCase))
        {
            long cacheAgeMs = _uiPageCacheUsedAt == default ? -1 : (long)(DateTime.UtcNow - _uiPageCacheUsedAt).TotalMilliseconds;
            LogService.Info("perf", $"SECTION_SOAK_UI_STATE children={ContentStack.Children.Count} pageCache={_uiPageCache?.Count ?? -1} rows={_uiVirtualRowsCache?.Length ?? -1} map={_uiVirtualMapCache?.Count ?? -1} cacheAgeMs={cacheAgeMs} navGen={baselineNavigationGeneration}");
        }
        LogService.Info("perf", $"SECTION_SOAK_BASELINE section={section} ws={baseline.WorkingSetMb}MB private={baseline.PrivateMb}MB managed={baseline.ManagedMb}MB handles={baseline.Handles}");

        for (int i = 0; i < 500; i++)
        {
            await ShowSectionAsync(section);
            EnsureNavigationHealthy(section);
            await Task.Delay(4);
            if ((i + 1) % 100 == 0)
            {
                var checkpoint = PerformanceTelemetryService.GetSnapshot();
                LogService.Info("perf", $"SECTION_SOAK_CHECK section={section} navigations={i + 1} wsDelta={checkpoint.WorkingSetMb - baseline.WorkingSetMb}MB privateDelta={checkpoint.PrivateMb - baseline.PrivateMb}MB managedDelta={checkpoint.ManagedMb - baseline.ManagedMb}MB handleDelta={checkpoint.Handles - baseline.Handles}");
            }
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var final = PerformanceTelemetryService.GetSnapshot();
        long ws = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateMb = final.PrivateMb - baseline.PrivateMb;
        long managed = final.ManagedMb - baseline.ManagedMb;
        int handles = final.Handles - baseline.Handles;
        LogService.Info("perf", $"SECTION_SOAK section={section} navigations=500 wsDelta={ws}MB privateDelta={privateMb}MB managedDelta={managed}MB handleDelta={handles} navGenDelta={_navigationGeneration - baselineNavigationGeneration}");
        if (ws > 96 || privateMb > 128 || managed > 48 || handles > 500)
            throw new InvalidOperationException($"Section soak exceeded threshold: section={section} ws={ws}MB private={privateMb}MB managed={managed}MB handles={handles}");
    }

    public async Task RunUiCacheResidencyAuditAsync()
    {
        string[] preferred =
        {
            "debloat", "system", "privacy", "ui", "update", "components",
            "spicetify", "network", "storage", "gpu", "power", "settings",
            "startup", "restore", "fixer"
        };
        var available = CatalogService.Sections.Select(x => x.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] sections = preferred.Where(available.Contains).ToArray();

        await Task.Delay(6500);

        foreach (string section in sections)
        {
            _sub = null;
            await ShowSectionAsync(section);
            EnsureNavigationHealthy(section);
            await Task.Delay(35);
        }

        await Task.Delay(1000);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var populated = PerformanceTelemetryService.GetSnapshot();
        LogService.Info("perf", $"UI_CACHE_RESIDENCY_POPULATED sections={sections.Length} ws={populated.WorkingSetMb}MB private={populated.PrivateMb}MB managed={populated.ManagedMb}MB handles={populated.Handles}");

        TrimUiPageCachesForMemoryPressure();
        await Task.Delay(750);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var trimmed = PerformanceTelemetryService.GetSnapshot();
        LogService.Info("perf", $"UI_CACHE_RESIDENCY_TRIMMED ws={trimmed.WorkingSetMb}MB private={trimmed.PrivateMb}MB managed={trimmed.ManagedMb}MB handles={trimmed.Handles} freedWs={populated.WorkingSetMb - trimmed.WorkingSetMb}MB freedPrivate={populated.PrivateMb - trimmed.PrivateMb}MB freedManaged={populated.ManagedMb - trimmed.ManagedMb}MB freedHandles={populated.Handles - trimmed.Handles}");

        long totalMs = 0;
        long maxMs = 0;
        string slowest = string.Empty;
        foreach (string section in sections)
        {
            _sub = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await ShowSectionAsync(section);
            sw.Stop();
            EnsureNavigationHealthy(section);
            totalMs += sw.ElapsedMilliseconds;
            if (sw.ElapsedMilliseconds > maxMs)
            {
                maxMs = sw.ElapsedMilliseconds;
                slowest = section;
            }
            await Task.Delay(15);
        }

        await Task.Delay(500);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var rebuilt = PerformanceTelemetryService.GetSnapshot();
        double avgMs = sections.Length == 0 ? 0 : totalMs / (double)sections.Length;
        LogService.Info("perf", $"UI_CACHE_RESIDENCY_REBUILD sections={sections.Length} avgMs={avgMs:F1} maxMs={maxMs} slowest={slowest} ws={rebuilt.WorkingSetMb}MB private={rebuilt.PrivateMb}MB reboundPrivate={rebuilt.PrivateMb - trimmed.PrivateMb}MB");
        LogService.Info("perf", "UI_CACHE_RESIDENCY_SMOKE_OK");
    }

    public async Task RunCriticalSectionLeakAuditAsync()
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

        // Sample handle count after the warm baseline and after each navigation cycle.
        // This distinguishes sustained retention from a transient final-cycle spike.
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

    private void EnsureNavigationHealthy(string section)
    {
        if (!string.IsNullOrWhiteSpace(_lastNavigationErrorId))
            throw new InvalidOperationException($"Regression: sekce {section} selhala, ID {_lastNavigationErrorId}.");
    }
}
