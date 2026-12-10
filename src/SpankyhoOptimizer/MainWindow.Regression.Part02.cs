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


}
