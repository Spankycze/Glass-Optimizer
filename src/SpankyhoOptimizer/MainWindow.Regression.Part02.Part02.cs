using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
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
        var (sections, phase, initialWarmMs, startupSettleMs, prewarmNavMs, baselineSettleGcMs) = await CriticalLeakWarmPhaseAsync();
        await CriticalLeakMeasuredPhaseAsync(sections, phase, initialWarmMs, startupSettleMs, prewarmNavMs, baselineSettleGcMs);
    }

    private void EnsureNavigationHealthy(string section)
    {
        if (!string.IsNullOrWhiteSpace(_lastNavigationErrorId))
            throw new InvalidOperationException($"Regression: sekce {section} selhala, ID {_lastNavigationErrorId}.");
    }
}
