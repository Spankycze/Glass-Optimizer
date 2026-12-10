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

    private void BuildStartupBackgroundPhase(List<StartupEntry> systemItems, IReadOnlyDictionary<string, StartupInsight>? immediateInsights, int immediateInsightRows)
    {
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
                        var systemRows = BuildStartupRows(systemItems, immediateInsights, immediateInsightRows, false).Rows;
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
    }
}
