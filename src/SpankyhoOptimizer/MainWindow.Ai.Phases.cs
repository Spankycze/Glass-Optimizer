using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Task BuildAiPageAsyncPhase(CancellationToken token)
    {
        const string cacheKey = "ai|";
        if (!_tweakCache.TryGetValue(cacheKey, out _tweaks))
            _tweakCache[cacheKey] = _tweaks = CatalogService.GetTweaks("ai");

        bool staleDetection = !_tweakCacheTime.TryGetValue(cacheKey, out var detectedAt) || DateTime.UtcNow - detectedAt > TimeSpan.FromSeconds(90);
        if (_aiPageCache != null)
        {
            _aiPageCacheAt = DateTime.UtcNow;
            foreach (var element in _aiPageCache) AttachCachedElement(element);
            UpdateDirtyState();
            if (staleDetection) SafeTaskService.Forget(
                DetectAiStateAsync(cacheKey, _tweaks.ToArray(), _navigationGeneration, token),
                "ai",
                "Background AI detect");
            return Task.CompletedTask;
        }

        var heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heroActions.Children.Add(PrimaryQuickButton("Vybrat AI moduly", ShowAiSelectionAsync));
        heroActions.Children.Add(QuickButton("Obnovit modul", ShowAiRevertDialogAsync));
        ContentStack.Children.Add(BuildModernSectionHero(
            "ai",
            "AI Debloater",
            "Windows AI komponenty s přesným výběrem a vratnými moduly.",
            "OVLÁDÁNÍ AI",
            "Copilot • Recall • AI úlohy • aplikace • systémové komponenty",
            heroActions));
        ContentStack.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric("Moduly", AiChoices.Length.ToString(), "Dostupné operace"),
            BuildDashboardMetric("Doporučené", AiChoices.Count(x => x.Recommended).ToString(), "Běžné vratné zásahy", "SpankySuccessBrush"),
            BuildDashboardMetric("Pokročilé", AiChoices.Count(x => x.Advanced).ToString(), "Systémové komponenty a soubory", "SpankyWarningBrush"),
            BuildDashboardMetric("Obnova", "ON", "Bod obnovení před pokročilými změnami", "SpankySuccessBrush")));
        var aiActions = new StackPanel { Spacing = 8 };
        aiActions.Children.Add(ActionCard("Vybrat AI moduly", "Copilot, Recall, AI úlohy, aplikace, AI Components, Notepad Rewrite a pokročilé moduly.", "Otevřít výběr", ShowAiSelectionAsync));
        aiActions.Children.Add(ActionCard("Obnovit AI modul", "Vrátí konkrétní modul do původního stavu.", "Obnovit", ShowAiRevertDialogAsync));
        ContentStack.Children.Add(BuildDashboardExpander("Další AI nástroje", "Výběr, obnova a údržba AI komponent", aiActions, expanded: true));
        _aiPageCache = SnapshotChildren(ContentStack);
        _aiPageCacheAt = DateTime.UtcNow;
        UpdateDirtyState();
        if (staleDetection) SafeTaskService.Forget(
                DetectAiStateAsync(cacheKey, _tweaks.ToArray(), _navigationGeneration, token),
                "ai",
                "Background AI detect");
        return Task.CompletedTask;
    }
}

