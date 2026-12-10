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

    private (int PageGeneration, System.Diagnostics.Stopwatch Perf, int Loaded, int Recommended, int UnsafeCount, int Optimized, int ProtectedCount) BuildDriverManagerCountsPhase(CancellationToken token)
    {
        int pageGeneration = unchecked(++_driverPageLoadGeneration);
        var perf = System.Diagnostics.Stopwatch.StartNew();
        token.ThrowIfCancellationRequested();

        long heroStartMs = perf.ElapsedMilliseconds;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(PrimaryQuickButton("Vybrat co vypnout", () => ShowComponentDisableSelectorAsync("Ovladače")));
        ContentStack.Children.Add(BuildSectionHero("components", "OVLADAČE", "Ovladače", "Volitelné a starší systémové ovladače", actions));
        long heroMs = perf.ElapsedMilliseconds - heroStartMs;

        long advisorStartMs = perf.ElapsedMilliseconds;
        BuildComponentAdvisor();
        long advisorMs = perf.ElapsedMilliseconds - advisorStartMs;

        long countStartMs = perf.ElapsedMilliseconds;
        int loaded = _tweaks.Count(x => x.IsLoaded);
        int recommended = _tweaks.Count(x => x.Recommended && x.Risk != TweakRisk.Advanced);
        int unsafeCount = _tweaks.Count(x => x.Risk == TweakRisk.Advanced);
        int optimized = _tweaks.Count(x => x.IsLoaded && x.Current && x.Risk != TweakRisk.Advanced);
        int protectedCount = _tweaks.Count(x => x.Risk == TweakRisk.Advanced);
        long countsMs = perf.ElapsedMilliseconds - countStartMs;
        return (pageGeneration, perf, loaded, recommended, unsafeCount, optimized, protectedCount);
    }

    private void BuildDriverSummaryDeferredPhase(CancellationToken token, int pageGeneration, StackPanel summaryHost, int loaded, int recommended, int optimized, int protectedCount)
    {
            if (token.IsCancellationRequested ||
                pageGeneration != _driverPageLoadGeneration ||
                _section != "components" ||
                _sub != "Ovladače" ||
                summaryHost.Children.Count > 0)
                return;

            var summaryPerf = System.Diagnostics.Stopwatch.StartNew();
            summaryHost.Children.Add(BuildPageSummaryStrip(
                ("Doporučené", recommended.ToString(), recommended > 0 ? "SpankyInfoBrush" : "SpankySuccessBrush"),
                ("Načteno", $"{loaded}/{_tweaks.Count}", loaded == _tweaks.Count ? "SpankySuccessBrush" : "SpankyInfoBrush"),
                ("Optimalizováno", optimized.ToString(), "SpankySuccessBrush"),
                ("Chráněné", protectedCount.ToString(), "SpankyWarningBrush")));
            LogService.Info("performance", $"COMPONENT_DRIVER_SUMMARY_DEFERRED ms={summaryPerf.ElapsedMilliseconds}");
    }

    private void BuildDriverRowsDeferredPhase(CancellationToken token, int pageGeneration, StackPanel driverRowsHost)
    {
            if (token.IsCancellationRequested ||
                pageGeneration != _driverPageLoadGeneration ||
                _section != "components" ||
                _sub != "Ovladače")
                return;

            var deferredPerf = System.Diagnostics.Stopwatch.StartNew();
            long rowVmStartMs = deferredPerf.ElapsedMilliseconds;
            var rows = GetOrCreateDriverRows();
            long rowVmMs = deferredPerf.ElapsedMilliseconds - rowVmStartMs;

            long resourceStartMs = deferredPerf.ElapsedMilliseconds;
            var rowTemplate = UiResourceService.Get<DataTemplate>("TweakVirtualRowTemplate");
            var itemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel");
            long resourceMs = deferredPerf.ElapsedMilliseconds - resourceStartMs;

            long listStartMs = deferredPerf.ElapsedMilliseconds;
            var list = new ListView
            {
                MaxHeight = 700,
                SelectionMode = ListViewSelectionMode.None,
                ItemsSource = rows,
                ItemTemplate = rowTemplate,
                ItemsPanel = itemsPanel
            };
            _driverVirtualList = list;
            long listMs = deferredPerf.ElapsedMilliseconds - listStartMs;

            driverRowsHost.Children.Clear();
            driverRowsHost.Children.Add(list);
            SafeTaskService.Forget(ScheduleDriverTweakStateLoadAsync(token, pageGeneration), "drivers", "Driver tweak state debounce");
            LogService.Info("performance",
                $"COMPONENT_DRIVER_ROWS_DEFERRED rowVmMs={rowVmMs} resourceMs={resourceMs} listMs={listMs} totalMs={deferredPerf.ElapsedMilliseconds}");
    }
}

