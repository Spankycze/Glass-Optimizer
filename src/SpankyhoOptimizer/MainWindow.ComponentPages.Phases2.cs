using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Task BuildDriverManagerPageAsyncPhase(CancellationToken token)
    {
        var (pageGeneration, perf, loaded, recommended, unsafeCount, optimized, protectedCount) = BuildDriverManagerCountsPhase(token);

        long summaryStartMs = perf.ElapsedMilliseconds;
        var summaryHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(summaryHost);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            BuildDriverSummaryDeferredPhase(token, pageGeneration, summaryHost, loaded, recommended, optimized, protectedCount);
        });
        long summaryMs = perf.ElapsedMilliseconds - summaryStartMs;

        long shellMs = perf.ElapsedMilliseconds;

        var legacy = new StackPanel { Spacing = 7 };
        legacy.Children.Add(new TextBlock
        {
            Text = $"DOPORUČENÉ {recommended}   •   RIZIKOVÉ {unsafeCount}   •   HOTOVO {optimized}   •   CHRÁNĚNÉ {protectedCount}   •   STAV {loaded}/{_tweaks.Count}",
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var driverRowsHost = new StackPanel();
        driverRowsHost.Children.Add(new TextBlock
        {
            Text = "Načítám volitelné ovladače…",
            Foreground = TextSecondaryBrush()
        });
        legacy.Children.Add(driverRowsHost);

        ContentStack.Children.Add(BuildSectionSurface(
            "components",
            "Volitelné starší ovladače",
            "Všechny možnosti jsou dostupné hned; vizuální řádky se vytváří jen podle potřeby.",
            legacy));

        long attachMs = perf.ElapsedMilliseconds - shellMs;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            BuildDriverRowsDeferredPhase(token, pageGeneration, driverRowsHost);
        });
        LogService.Info("performance",
            $"COMPONENT_DRIVER_UI_PHASE tweaks={_tweaks.Count} shellMs={shellMs} rowsMs=0 attachMs={attachMs} totalMs={perf.ElapsedMilliseconds} virtualized=true deferredRows=true");
        return Task.CompletedTask;
    }
}

