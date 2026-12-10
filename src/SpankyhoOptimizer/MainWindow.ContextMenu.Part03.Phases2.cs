using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (StackPanel EssentialToggles, Border AdvancedCard, Border MaintenanceCard, StackPanel Toggles, StackPanel Maintenance, long MaintenanceMs) BuildContextMenuRows(
        ContextMenuUiState contextState, System.Diagnostics.Stopwatch perf, int cacheStart, long introMs, long toggleMs)
    {
        var essentialToggles = new StackPanel { Spacing = 8 };
        ContentStack.Children.Add(BuildSectionSurface("ui", "Hlavní nastavení", "Klasické menu", essentialToggles));
        var toggles = new StackPanel { Spacing = 8 };
        var advancedCard = BuildDashboardExpander(
            "Další příkazy", "Terminál, PowerShell, soubory a systémové nástroje", toggles);
        ContentStack.Children.Add(advancedCard);
        long rowsMs = perf.ElapsedMilliseconds - introMs - toggleMs;

        var maintenance = new StackPanel { Spacing = 8 };
        var maintenanceCard = BuildDashboardExpander(
            "Správa a údržba", "Ověření • rozšíření • Explorer • obnova", maintenance);
        ContentStack.Children.Add(maintenanceCard);
        long maintenanceMs = perf.ElapsedMilliseconds - introMs - toggleMs - rowsMs;
        for (int i = cacheStart; i < ContentStack.Children.Count; i++) contextState.Elements.Add(ContentStack.Children[i]);
        _contextMenuUiCache = contextState;
        _contextMenuUiCacheAt = default;
        ScheduleContextMenuUiStateRefresh(contextState, force: true);
        return (essentialToggles, advancedCard, maintenanceCard, toggles, maintenance, maintenanceMs);
    }

    private void QueueContextMenuDeferredRows(
        ContextMenuUiState contextState, StackPanel essentialToggles, Border advancedCard, Border maintenanceCard,
        StackPanel toggles, StackPanel maintenance, long maintenanceMs)
    {
        var contextMenuRowFactories = QueueContextMenuFactoriesPhase(contextState);
        var maxHolder = new long[1];
        QueueContextMenuRowPhase(contextMenuRowFactories, essentialToggles, toggles, maintenance, contextState, maxHolder, 0, false, false, null);
        // The two collapsed groups stay lightweight until explicitly opened.
        // WinUI keeps the existing cached elements after first expansion.
        if (advancedCard.Child is Expander advancedExpander)
        {
            bool advancedQueued = false;
            advancedExpander.Expanding += (_, _) =>
            {
                if (advancedQueued) return;
                advancedQueued = true;
                QueueContextMenuRowPhase(contextMenuRowFactories, essentialToggles, toggles, maintenance, contextState, maxHolder, 1, true, false, () => advancedQueued = false);
            };
        }
        if (maintenanceCard.Child is Expander maintenanceExpander)
        {
            bool maintenanceQueued = false;
            maintenanceExpander.Expanding += (_, _) =>
            {
                if (maintenanceQueued) return;
                maintenanceQueued = true;
                QueueContextMenuRowPhase(contextMenuRowFactories, essentialToggles, toggles, maintenance, contextState, maxHolder, contextMenuRowFactories.Length, false, true, () => maintenanceQueued = false);
            };
        }
    }
}

