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
        if (cachedItems == null)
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
            return;
        }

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

        StartupRowViewModel[] BuildRows(IReadOnlyList<StartupEntry> entries, bool allowDelete)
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
            return result;
        }

        var rows = BuildRows(appItems, allowDelete: true);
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

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Obnovit", () => { StartupManagerService.InvalidateCache(invalidateTaskScheduler: true); InvalidateStartupPageCache(); return ShowSectionAsync("startup"); }));

        var delta = StartupManagerService.LastDelta;
        string deltaText = delta.HasChanges ? $" • změny {delta.Summary}" : " • bez nových změn";
        // This is a single HKCU registry read. Running it through Task.Run adds a cold
        // scheduler hop to first Startup navigation that costs more than the read itself.
        bool startupDelayDisabled = IsStartupDelayDisabled();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "startup") return;

        var startupHeroHost = new StackPanel { Spacing = 10 };
        ContentStack.Children.Add(startupHeroHost);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "startup" ||
                !ContentStack.Children.Contains(startupHeroHost) ||
                startupHeroHost.Children.Count > 0) return;

            var deferredHeroPerf = System.Diagnostics.Stopwatch.StartNew();
            startupHeroHost.Children.Add(BuildModernSectionHero(
                "startup",
                "Po spuštění",
                "Běžné aplikace jsou nahoře; Windows a systémové položky mají vlastní oddělenou sekci.",
                "STARTUP MANAGER",
                $"{appItems.Count} aplikací • {systemItems.Count} systémových • {enabledCount} zapnuto • {orphanedCount} chybějících souborů{deltaText}",
                actions));
            startupHeroHost.Children.Add(BuildDashboardMetricGrid(
                BuildDashboardMetric("Aplikace", appItems.Count.ToString(), orphanedCount == 0 ? "Běžné startup položky" : $"{orphanedCount} položek odkazuje na chybějící soubor"),
                BuildDashboardMetric("Zapnuto", enabledCount.ToString(), "Běžné aplikace při startu", "SpankySuccessBrush"),
                BuildDashboardMetric("Systém", systemItems.Count.ToString(), "Oddělená systémová sekce"),
                BuildDashboardMetric("Prodleva", startupDelayDisabled ? "Vypnuto" : "Výchozí", startupDelayDisabled ? "Bez prodlevy" : "Výchozí Windows")));
            LogService.Info("performance", $"STARTUP_HERO_DEFERRED totalMs={deferredHeroPerf.ElapsedMilliseconds}");
        });

        long heroMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs - rowsMs;
        var delayActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        delayActions.Children.Add(PrimaryQuickButton("Vypnout prodlevu po spuštění", async () => { await SetStartupDelayAsync(true); InvalidateStartupPageCache(); await ShowSectionAsync("startup"); }));
        delayActions.Children.Add(QuickButton("Výchozí Windows", async () => { await SetStartupDelayAsync(false); InvalidateStartupPageCache(); await ShowSectionAsync("startup"); }));
        long delayReadMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs - rowsMs - heroMs;
        token.ThrowIfCancellationRequested();

        ContentStack.Children.Add(BuildFlatSectionHeader(
            "Ostatní aplikace",
            "Běžné aplikace a další nesystémové položky po spuštění"));
        var appHost = new StackPanel();
        appHost.Children.Add(new TextBlock
        {
            Text = "Načítám aplikace po spuštění…",
            Foreground = TextSecondaryBrush()
        });
        ContentStack.Children.Add(BuildSectionSurface(
            "startup",
            "Aplikace po spuštění",
            $"{appItems.Count} běžných položek • systémové věci jsou oddělené níže",
            appHost));

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "startup" ||
                appHost.Parent == null) return;

            var deferredAppList = new ListView
            {
                MaxHeight = 650,
                SelectionMode = ListViewSelectionMode.None,
                ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel"),
                ItemTemplate = UiResourceService.Get<DataTemplate>("StartupRowTemplateV209"),
                ItemsSource = rows
            };
            _startupVirtualList = deferredAppList;
            appHost.Children.Clear();
            appHost.Children.Add(deferredAppList);
            LogService.Info("performance",
                $"STARTUP_APP_LIST_DEFERRED rows={rows.Length}");
        });

        var backgroundSlot = new StackPanel();
        ContentStack.Children.Add(backgroundSlot);
        ScheduleBackgroundActivityPanel(appItems, token, backgroundSlot);

        if (systemItems.Count > 0)
        {
            var systemHost = new StackPanel();
            systemHost.Children.Add(new TextBlock
            {
                Text = "Rozbal pro zobrazení systémových položek. Běžné aplikace zůstávají oddělené.",
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            var systemCard = BuildDashboardExpander(
                "Windows / systém",
                $"{systemItems.Count} chráněných a systémových položek • pouze na vyžádání",
                systemHost);
            ContentStack.Children.Add(systemCard);
            if (systemCard.Child is Expander systemExpander)
            {
                _startupSystemExpander = systemExpander;
                bool populated = false;
                void PopulateSystemRows()
                {
                    if (populated) return;
                    CancellationToken currentToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
                    int currentGeneration = _navigationGeneration;
                    if (currentToken.IsCancellationRequested || _section != "startup") return;
                    populated = true;
                    if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (currentToken.IsCancellationRequested ||
                            currentGeneration != _navigationGeneration || _section != "startup")
                        {
                            populated = false;
                            return;
                        }
                        var systemRows = BuildRows(systemItems, allowDelete: false);
                        var list = new ListView
                        {
                            MaxHeight = 460,
                            SelectionMode = ListViewSelectionMode.None,
                            ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel"),
                            ItemTemplate = UiResourceService.Get<DataTemplate>("StartupRowTemplateV209"),
                            ItemsSource = systemRows
                        };
                        _startupSystemList = list;
                        systemHost.Children.Clear();
                        systemHost.Children.Add(list);
                        LogService.Info("performance",
                            $"STARTUP_SYSTEM_LIST_ON_EXPAND rows={systemRows.Length}");
                    }))
                        populated = false;
                }
                _startupSystemRowsLoad = PopulateSystemRows;
                systemExpander.Expanding += (_, _) => PopulateSystemRows();
            }
        }
        else
        {
            ContentStack.Children.Add(BuildSectionSurface(
                "startup",
                "Windows / systém",
                "Nebyly nalezeny žádné systémové položky",
                new TextBlock { Text = "Žádné systémové položky po spuštění.", Foreground = TextSecondaryBrush() }));
        }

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
        try
        {
            var insights = await Task.Run(
                () => SystemInsightService.GetStartupInsightsAsync(items, token),
                token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            // The rows were initialized from these exact verified insights.
            // Reapplying an identical dictionary would schedule three more
            // dispatcher turns for 26 unchanged startup buttons. The verifier
            // above still runs so changes to executable stamps are discovered.
            if (initiallyRenderedInsights != null &&
                ReferenceEquals(initiallyRenderedInsights, insights))
            {
                LogService.Info("performance",
                    $"STARTUP_INSIGHTS_DEFERRED reused={rows.Length}/{rows.Length} ms={sw.ElapsedMilliseconds} batches=0 verified=true");
                return;
            }

            int applied = 0;
            void QueueInsightBatch(int start)
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (token.IsCancellationRequested ||
                        generation != _navigationGeneration ||
                        _section != "startup" ||
                        _startupVirtualList?.ItemsSource is not StartupRowViewModel[] currentRows ||
                        !ReferenceEquals(currentRows, rows))
                        return;

                    var batch = System.Diagnostics.Stopwatch.StartNew();
                    int end = Math.Min(start + 12, rows.Length);
                    for (int i = start; i < end; i++)
                    {
                        var row = rows[i];
                        insights.TryGetValue(row.Source.Id, out var insight);
                        row.ApplyInsight(insight);
                        if (insight != null) applied++;
                    }

                    LogService.Info("performance",
                        $"STARTUP_INSIGHTS_BATCH start={start} added={end - start} ms={batch.ElapsedMilliseconds} applied={applied}");

                    if (end < rows.Length)
                    {
                        QueueInsightBatch(end);
                        return;
                    }

                    LogService.Info("performance",
                        $"STARTUP_INSIGHTS_DEFERRED applied={applied}/{rows.Length} ms={sw.ElapsedMilliseconds} batched=true");
                });
            }

            for (int i = 0; i < 40 && _startupVirtualList == null &&
                 !token.IsCancellationRequested &&
                 generation == _navigationGeneration &&
                 _section == "startup"; i++)
                await Task.Delay(25, token).ConfigureAwait(false);

            QueueInsightBatch(0);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("startup", "Deferred startup insights failed", ex); }
    }
}
