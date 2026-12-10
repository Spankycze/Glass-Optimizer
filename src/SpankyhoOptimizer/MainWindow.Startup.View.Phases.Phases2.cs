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

    private async Task<(long HeroMs, long DelayReadMs, StackPanel DelayActions)> BuildStartupDelayAndSectionsAsyncPhase(CancellationToken token, System.Diagnostics.Stopwatch perf, int generation, long dataMs, long insightMs, long listSetupMs, long rowsMs, List<StartupEntry> appItems, StartupRowViewModel[] rows)
    {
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
        return (heroMs, delayReadMs, delayActions);
    }
}

