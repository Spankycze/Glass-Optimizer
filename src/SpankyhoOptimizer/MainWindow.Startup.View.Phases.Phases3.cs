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

    private (bool Proceeded, bool StartupDelayDisabled) BuildStartupHeroPhase(CancellationToken token, int generation, int orphanedCount, List<StartupEntry> appItems, List<StartupEntry> systemItems, int enabledCount)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Obnovit", () => { StartupManagerService.InvalidateCache(invalidateTaskScheduler: true); InvalidateStartupPageCache(); return ShowSectionAsync("startup"); }));

        var delta = StartupManagerService.LastDelta;
        string deltaText = delta.HasChanges ? $" • změny {delta.Summary}" : " • bez nových změn";
        // This is a single HKCU registry read. Running it through Task.Run adds a cold
        // scheduler hop to first Startup navigation that costs more than the read itself.
        bool startupDelayDisabled = IsStartupDelayDisabled();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "startup") return (false, startupDelayDisabled);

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
        return (true, startupDelayDisabled);
    }
}

