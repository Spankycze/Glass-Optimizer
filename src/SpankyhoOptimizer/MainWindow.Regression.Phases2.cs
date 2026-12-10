using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    public async Task RunSoakAuditAsyncPhase(bool settleStartup = false)
    {
        if (settleStartup)
        {
            await Task.Delay(6500);
            LogService.Info("perf", "SOAK_SETTLE_OK startupDeferredWorkWindowMs=6500");
        }

        string[] sections = { "network", "storage", "gpu", "power", "settings" };
        // Warm WinUI/Composition/native caches before the retention baseline.
        var cold = PerformanceTelemetryService.GetSnapshot();
        for (int warmCycle = 0; warmCycle < 3; warmCycle++)
        {
            foreach (string section in sections)
            {
                await ShowSectionAsync(section);
                await Task.Yield();
            }
        }
        await Task.Delay(450);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var baseline = PerformanceTelemetryService.GetSnapshot();
        LogService.Info("perf", $"SOAK_WARMUP wsDelta={baseline.WorkingSetMb - cold.WorkingSetMb}MB privateDelta={baseline.PrivateMb - cold.PrivateMb}MB managedDelta={baseline.ManagedMb - cold.ManagedMb}MB handleDelta={baseline.Handles - cold.Handles}");
        int navigations = 0;
        var sectionHandleDelta = sections.ToDictionary(x => x, _ => 0, StringComparer.OrdinalIgnoreCase);
        var sectionPrivateDelta = sections.ToDictionary(x => x, _ => 0L, StringComparer.OrdinalIgnoreCase);
        var sectionTotalMs = sections.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        var sectionMaxMs = sections.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        for (int cycle = 0; cycle < 20; cycle++)
        {
            foreach (string section in sections)
            {
                var beforeSection = PerformanceTelemetryService.GetSnapshot();
                long navigationStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                await ShowSectionAsync(section);
                double navigationMs = System.Diagnostics.Stopwatch.GetElapsedTime(navigationStarted).TotalMilliseconds;
                sectionTotalMs[section] += navigationMs;
                sectionMaxMs[section] = Math.Max(sectionMaxMs[section], navigationMs);
                EnsureNavigationHealthy(section);
                navigations++;
                await Task.Yield();
                var afterSection = PerformanceTelemetryService.GetSnapshot();
                sectionHandleDelta[section] += afterSection.Handles - beforeSection.Handles;
                sectionPrivateDelta[section] += afterSection.PrivateMb - beforeSection.PrivateMb;
                if (cycle == 19)
                {
                    LogService.Info("perf", $"SOAK_SECTION section={section} privateDelta={afterSection.PrivateMb - beforeSection.PrivateMb}MB wsDelta={afterSection.WorkingSetMb - beforeSection.WorkingSetMb}MB managedDelta={afterSection.ManagedMb - beforeSection.ManagedMb}MB handleDelta={afterSection.Handles - beforeSection.Handles} cumulativeHandleDelta={sectionHandleDelta[section]} cumulativePrivateDelta={sectionPrivateDelta[section]}MB");
                }
            }
            if (cycle is 0 or 4 or 9 or 14 or 19)
            {
                var checkpoint = PerformanceTelemetryService.GetSnapshot();
                LogService.Info("perf", $"SOAK_CHECK cycle={cycle + 1} ws={checkpoint.WorkingSetMb}MB private={checkpoint.PrivateMb}MB managed={checkpoint.ManagedMb}MB handles={checkpoint.Handles}");
            }
            // Give deferred work a wall-clock opportunity once per cycle rather than after all 5 navigations.
            await Task.Delay(5);
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var final = PerformanceTelemetryService.GetSnapshot();
        long ws = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateMb = final.PrivateMb - baseline.PrivateMb;
        long managed = final.ManagedMb - baseline.ManagedMb;
        int handles = final.Handles - baseline.Handles;
        foreach (string section in sections)
            LogService.Info("perf", $"SOAK_NAV_TIMING section={section} runs=20 avgMs={sectionTotalMs[section] / 20.0:F3} maxMs={sectionMaxMs[section]:F3}");
        LogService.Info("perf", $"SOAK_AUDIT navigations={navigations} wsDelta={ws}MB privateDelta={privateMb}MB managedDelta={managed}MB handleDelta={handles}");
        if (ws > 128 || managed > 64 || handles > 300)
            throw new InvalidOperationException($"Soak audit exceeded threshold: nav={navigations} ws={ws} managed={managed} handles={handles}");
    }
}

