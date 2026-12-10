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

    private bool BuildStartupManagerCold(CancellationToken token)
    {
        var coldActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        coldActions.Children.Add(QuickButton("Obnovit", () => { StartupManagerService.InvalidateCache(invalidateTaskScheduler: true); InvalidateStartupPageCache(); return ShowSectionAsync("startup"); }));
        ContentStack.Children.Add(BuildModernSectionHero(
            "startup",
            "Po spuštění",
            "Startup aplikace a Windows Startup Delay v jednom přehledu.",
            "STARTUP",
            "Načítám položky po spuštění…",
            coldActions));

        var loading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        loading.Children.Add(new ProgressRing { IsActive = true, Width = 22, Height = 22 });
        loading.Children.Add(new TextBlock { Text = "Načítám běžné startup aplikace; Windows/System položky budou zvlášť dole…", VerticalAlignment = VerticalAlignment.Center, Foreground = TextSecondaryBrush() });
        ContentStack.Children.Add(BuildSectionSurface("startup", "Startup aplikace", "Běžné aplikace nahoře • Windows/System odfiltrováno", loading));

        int coldGeneration = _navigationGeneration;
        _startupHydrationTask ??= HydrateStartupManagerAfterFirstFrameAsync(token, coldGeneration);
        SafeTaskService.Forget(_startupHydrationTask, "startup", "Startup inventory hydration");
        return true;
    }

    private (int, IReadOnlyList<StartupEntry>, long, long, long, List<StartupEntry>, List<StartupEntry>, int, IReadOnlyDictionary<string, StartupInsight>?, int) LoadStartupManagerData(CancellationToken token, IReadOnlyList<StartupEntry>? cachedItems, System.Diagnostics.Stopwatch perf)
    {
        int generation = _navigationGeneration;
        var items = cachedItems;
        long dataMs = perf.ElapsedMilliseconds;
        token.ThrowIfCancellationRequested();
        var immediateInsights = SystemInsightService.TryGetStartupInsightsForExactSnapshot(items);
        int immediateInsightRows = 0;

        // Main list shows user/third-party startup entries. Windows/System entries stay in
        // a separate collapsed expander lower on the page.
        long insightMs = 0;
        var sorted = items.ToArray();
        Array.Sort(sorted, static (a, b) =>
        {
            int enabled = b.Enabled.CompareTo(a.Enabled);
            return enabled != 0 ? enabled : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });
        long sortMs = perf.ElapsedMilliseconds - dataMs - insightMs;

        string windowsRoot = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
        var appItems = new List<StartupEntry>(sorted.Length);
        var systemItems = new List<StartupEntry>();
        int enabledCount = 0;
        foreach (var item in sorted)
        {
            if (IsWindowsSystemStartupEntry(item, windowsRoot))
            {
                systemItems.Add(item);
            }
            else
            {
                appItems.Add(item);
                if (item.Enabled) enabledCount++;
            }
        }
        long splitMs = perf.ElapsedMilliseconds - dataMs - insightMs - sortMs;
        long listSetupMs = sortMs + splitMs;
        return (generation, items, dataMs, insightMs, listSetupMs, appItems, systemItems, enabledCount, immediateInsights, immediateInsightRows);
    }

    private (StartupRowViewModel[] Rows, int ImmediateInsightRows) BuildStartupRows(IReadOnlyList<StartupEntry> entries, IReadOnlyDictionary<string, StartupInsight>? immediateInsights, int immediateInsightRows, bool allowDelete)
    {
        var result = new StartupRowViewModel[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            StartupEntry item = entries[i];
            StartupInsight? cachedInsight = null;
            if (immediateInsights != null &&
                immediateInsights.TryGetValue(item.Id, out var known))
            {
                cachedInsight = known;
                immediateInsightRows++;
            }
            result[i] = new StartupRowViewModel(
                item,
                insight: cachedInsight,
                (vm, enabled) => SafeTaskService.Forget(
                    ToggleStartupRowAsync(vm, enabled),
                    "startup",
                    "Toggle startup item"),
                allowDelete ? DeleteStartupRowAsync : null);
        }
        return (result, immediateInsightRows);
    }

    private (bool Proceeded, bool StartupDelayDisabled) BuildStartupHero(CancellationToken token, int generation, int orphanedCount, List<StartupEntry> appItems, List<StartupEntry> systemItems, int enabledCount)
    {
        return BuildStartupHeroPhase(token, generation, orphanedCount, appItems, systemItems, enabledCount);
    }

    private async Task<(long HeroMs, long DelayReadMs, StackPanel DelayActions)> BuildStartupDelayAndSectionsAsync(CancellationToken token, System.Diagnostics.Stopwatch perf, int generation, long dataMs, long insightMs, long listSetupMs, long rowsMs, List<StartupEntry> appItems, StartupRowViewModel[] rows)
    {
        return await BuildStartupDelayAndSectionsAsyncPhase(token, perf, generation, dataMs, insightMs, listSetupMs, rowsMs, appItems, rows);
    }

    private void BuildStartupBackground(CancellationToken token, List<StartupEntry> appItems, List<StartupEntry> systemItems, StartupRowViewModel[] rows, IReadOnlyDictionary<string, StartupInsight>? immediateInsights, int immediateInsightRows)
    {
        var backgroundSlot = new StackPanel();
        ContentStack.Children.Add(backgroundSlot);
        ScheduleBackgroundActivityPanel(appItems, token, backgroundSlot);

        BuildStartupBackgroundPhase(systemItems, immediateInsights, immediateInsightRows);
    }
}
