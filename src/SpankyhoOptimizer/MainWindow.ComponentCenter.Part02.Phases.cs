using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Task BuildTaskManagerPageAsyncPhase(CancellationToken token, int pageGeneration, System.Diagnostics.Stopwatch perf, System.Collections.Generic.IReadOnlyList<TaskInfo>? tasks, long snapshotMs, TaskRowViewModel[] source, ListView list, long listEndMs, long listMs, int recommended, long recommendedEndMs, StackPanel actions, long actionsEndMs, string summary)
    {
        ContentStack.Children.Add(BuildModernSectionHero(
            "components",
            "Task Scheduler",
            "Doporučené nastavení, ruční stav úloh a ochrana vybraných položek v jednom přehledu.",
            "ÚLOHY",
            summary,
            actions));
        long heroEndMs = perf.ElapsedMilliseconds;
        var metricsHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(metricsHost);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                pageGeneration != _taskPageLoadGeneration ||
                !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_sub, "Task Scheduler", StringComparison.Ordinal) ||
                metricsHost.Children.Count > 0)
                return;

            var metricsPerf = System.Diagnostics.Stopwatch.StartNew();
            metricsHost.Children.Add(BuildDashboardMetricGrid(
                BuildDashboardMetric("Celkem", tasks?.Count.ToString() ?? "…", "Naplánované úlohy"),
                BuildDashboardMetric("Aktivní", tasks == null ? "…" : source.Count(x => x.Enabled).ToString(), "Zapnuté", "SpankySuccessBrush"),
                BuildDashboardMetric("Vypnuté", tasks == null ? "…" : source.Count(x => !x.Enabled).ToString(), "Zakázané"),
                BuildDashboardMetric("Doporučené", recommended.ToString(), "Bez pokročilých zásahů")));
            LogService.Info("performance", $"COMPONENT_TASK_METRICS_DEFERRED ms={metricsPerf.ElapsedMilliseconds}");
        });
        long metricsEndMs = perf.ElapsedMilliseconds;
        var info = new TextBlock
        {
            Text = tasks == null ? "Načítám naplánované úlohy…" : TaskSummary(source),
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };
        ContentStack.Children.Add(BuildDashboardExpander(
            "Naplánované úlohy",
            "Ruční přepínače a detailní inventář",
            new StackPanel { Spacing = 8, Children = { info, list } }));
        long expanderEndMs = perf.ElapsedMilliseconds;
        bool refreshCachedSnapshot = tasks != null && TaskSchedulerService.NeedsBasicBackgroundRefresh;
        if (tasks == null || refreshCachedSnapshot)
            SafeTaskService.Forget(
                PopulateTaskRowsDeferredAsync(list, info, token, pageGeneration, forceRefresh: refreshCachedSnapshot),
                "tasks",
                refreshCachedSnapshot ? "Refresh cached task inventory" : "Deferred task inventory");
        LogService.Info("performance",
            $"COMPONENT_TASK_UI_PHASE snapshotMs={snapshotMs} listMs={listMs} recommendedMs={recommendedEndMs - listEndMs} actionsMs={actionsEndMs - recommendedEndMs} heroMs={heroEndMs - actionsEndMs} metricsMs={metricsEndMs - heroEndMs} expanderMs={expanderEndMs - metricsEndMs} totalMs={perf.ElapsedMilliseconds} cached={(tasks != null)} refreshQueued={refreshCachedSnapshot} rows={source.Length}");
        return Task.CompletedTask;
    }
}
