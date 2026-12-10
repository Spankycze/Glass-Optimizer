using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task WaitForHandlePlateauPhaseAsync(string phase)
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

    private async Task<(string[] Sections, PerformanceSnapshot Baseline, Dictionary<string, List<double>> NavigationTimings, Dictionary<string, long> NavigationHandleDelta)> RunNavigation500BaselinePhaseAsync()
    {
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
        await WaitForHandlePlateauPhaseAsync("baseline");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await WaitForHandlePlateauPhaseAsync("baseline-post-gc");
        var baseline = PerformanceTelemetryService.GetSnapshot();
        var navigationTimings = sections.ToDictionary(x => x, _ => new System.Collections.Generic.List<double>(50), StringComparer.OrdinalIgnoreCase);
        var navigationHandleDelta = sections.ToDictionary(x => x, _ => 0L, StringComparer.OrdinalIgnoreCase);
        return (sections, baseline, navigationTimings, navigationHandleDelta);
    }

    private async Task<int> RunNavigation500SoakLoopPhaseAsync(string[] sections, PerformanceSnapshot baseline, Dictionary<string, List<double>> navigationTimings, Dictionary<string, long> navigationHandleDelta)
    {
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
        return navigations;
    }
}

