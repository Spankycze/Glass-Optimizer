using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Microsoft.Win32;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task BuildStartupManagerAsync(CancellationToken token = default)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var cachedItems = StartupManagerService.TryGetMemoryDisplaySnapshot();
        if (cachedItems == null && BuildStartupManagerCold(token)) return;

        (var generation, var items, var dataMs, var insightMs, var listSetupMs, var appItems, var systemItems, var enabledCount, var immediateInsights, var immediateInsightRows) = LoadStartupManagerData(token, cachedItems, perf);

(var rows, immediateInsightRows) = BuildStartupRows(appItems, immediateInsights, immediateInsightRows, true);
        // Most visits need only the regular apps. Building view-models for
        // protected Windows/system entries waits until the user expands them.
        _startupVirtualList = null;
        _startupSystemList = null;
        _startupSystemExpander = null;
        _startupSystemRowsLoad = null;

        long rowsMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs;
        LogService.Info("performance",
            $"STARTUP_INSIGHTS_IMMEDIATE rows={immediateInsightRows}/{rows.Length} " +
            $"sameSnapshot={immediateInsights != null} extraUiBatchesStillVerify=true");
        int disabledCount = appItems.Count - enabledCount;
        int orphanedCount = rows.Count(x => x.IsOrphaned);


        (var heroProceeded, var startupDelayDisabled) = BuildStartupHero(token, generation, orphanedCount, appItems, systemItems, enabledCount);
        if (!heroProceeded) return;

        (var heroMs, var delayReadMs, var delayActions) = await BuildStartupDelayAndSectionsAsync(token, perf, generation, dataMs, insightMs, listSetupMs, rowsMs, appItems, rows);

        BuildStartupBackground(token, appItems, systemItems, rows, immediateInsights, immediateInsightRows);

        ContentStack.Children.Add(BuildFlatSectionHeader(
            "Správa startupu",
            "Systémové nastavení a Startup Delay"));

        ContentStack.Children.Add(BuildSectionSurface(
            "startup",
            "Startup Delay",
            startupDelayDisabled ? "Prodleva vypnutá" : "Windows default",
            delayActions));

        long attachMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs - rowsMs - heroMs - delayReadMs;

        // Always fingerprint the COMPLETE inventory, including the hidden
        // system rows. Hydration already verified this same snapshot; asking
        // the shared insight cache for just the 26 visible app rows generated
        // a second unrelated fingerprint and recomputed every signer.
        // Presentation below still applies insights only to visible app rows.
        SafeTaskService.Forget(
            EnrichStartupInsightsAsync(rows, items, immediateInsights, generation, token),
            "startup",
            "Deferred startup insights");

        if (StartupManagerService.NeedsBackgroundRefresh && _startupHydrationTask == null)
        {
            _startupHydrationTask = HydrateStartupManagerAsync(token, forceRefresh: true);
            SafeTaskService.Forget(_startupHydrationTask, "startup", "Startup persistent snapshot refresh");
        }

    }

    private async Task EnrichStartupInsightsAsync(
        StartupRowViewModel[] rows,
        IReadOnlyList<StartupEntry> items,
        IReadOnlyDictionary<string, StartupInsight>? initiallyRenderedInsights,
        int generation,
        CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await EnrichStartupInsightsAsyncPhase(rows, items, initiallyRenderedInsights, generation, token, sw);
    }
}