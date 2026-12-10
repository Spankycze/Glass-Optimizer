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
    private async Task LoadManagedServiceStatusAsync(StackPanel host, CancellationToken token, int generation)
    {
        try
        {
            var services = await Task.Run(ServiceCatalogService.ReadRecommendedStartTypes, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_sub, "Služby", StringComparison.Ordinal) || host.Parent == null)
                return;

            var expected = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["CscService"] = 4,
                ["DiagTrack"] = 4,
                ["MapsBroker"] = 3,
                ["StorSvc"] = 3
            };
            int matched = expected.Count(x => services.TryGetValue(x.Key, out int mode) && mode == x.Value);
            int missing = expected.Count(x => !services.ContainsKey(x.Key));

            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "components" || _sub != "Služby" || host.Parent == null) return;
                host.Children.Clear();
                host.Children.Add(BuildDashboardMetricGrid(
                    BuildDashboardMetric("Shoda", $"{matched}/{expected.Count}", "Doporučený Start", matched == expected.Count ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                    BuildDashboardMetric("Chybí", missing.ToString(), "Nedetekované služby", missing == 0 ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                    BuildDashboardMetric("Read-back", "ON", "Skutečný stav Windows", "SpankySuccessBrush"),
                    BuildDashboardMetric("Režim", "Safe", "Jen 4 řízené služby")));

                foreach (var item in expected)
                {
                    bool found = services.TryGetValue(item.Key, out int mode);
                    string actual = found ? ServiceStartTypeLabel(mode) : "Nenalezeno";
                    string wanted = ServiceStartTypeLabel(item.Value);
                    bool ok = found && mode == item.Value;
                    host.Children.Add(InsightRow(
                        item.Key,
                        $"{actual} • očekáváno {wanted}{(ok ? " • OK" : " • ODCHYLKA")}"));
                }

            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("services", "Managed service read-back failed", ex);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "components" || _sub != "Služby" || host.Parent == null) return;
                host.Children.Clear();
                host.Children.Add(new TextBlock
                {
                    Text = "Skutečný stav služeb se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                host.Children.Add(QuickButton("Načíst znovu", () =>
                    LoadManagedServiceStatusAsync(host, token, generation)));
                ShowActionFeedback("Služby", ActionFeedbackKind.Failed, ex.Message);
            });
        }
    }

    private static string ServiceStartTypeLabel(int startType) => startType switch
    {
        2 => "Automaticky",
        3 => "Ručně",
        4 => "Vypnuto",
        _ => $"Start={startType}"
    };

    private Task BuildTaskManagerPageAsync(CancellationToken token)
    {
        int pageGeneration = unchecked(++_taskPageLoadGeneration);
        var perf = System.Diagnostics.Stopwatch.StartNew();
        token.ThrowIfCancellationRequested();
        var tasks = TaskSchedulerService.TryGetBasicFreshSnapshot();
        long snapshotMs = perf.ElapsedMilliseconds;

        var source = tasks == null ? Array.Empty<TaskRowViewModel>() : GetTaskRows(tasks);
        var list = new ListView
        {
            MaxHeight = 650,
            SelectionMode = ListViewSelectionMode.None,
            ItemTemplate = TaskRowTemplate(),
            ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")
        };
        if (tasks != null)
            list.ItemsSource = source;
        long listEndMs = perf.ElapsedMilliseconds;
        long listMs = listEndMs - snapshotMs;

        int recommended = CatalogService.GetTweaks("components", "Task Scheduler")
            .Count(x => x.Recommended && x.Risk != TweakRisk.Advanced);
        long recommendedEndMs = perf.ElapsedMilliseconds;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        actions.Children.Add(ComponentRecommendedCtaButton("Doporučené podle toho, co používám", ShowComponentsContextDialogAsync));
        actions.Children.Add(QuickButton("Použít doporučené", ApplyTaskRecommendedPresetAsync));
        actions.Children.Add(QuickButton("Obnovit", async () =>
        {
            TaskSchedulerService.InvalidateCache();
            InvalidateComponentsPageCache("Task Scheduler");
            await ShowSectionAsync("components");
        }));
        long actionsEndMs = perf.ElapsedMilliseconds;

        string summary = tasks == null ? $"Načítám úlohy… • {recommended} doporučených" : $"{tasks.Count} úloh • {recommended} doporučených";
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

    private static string TaskSummary(IReadOnlyCollection<TaskRowViewModel> source)
    {
        int enabled = 0;
        int protectedCount = 0;
        foreach (var row in source)
        {
            if (row.Enabled) enabled++;
            if (!row.CanEdit) protectedCount++;
        }
        return $"Aktivní {enabled} • vypnuté {source.Count - enabled} • chráněné {protectedCount}";
    }

    private void QueueTaskRowsApply(ListView list, TextBlock info, IReadOnlyList<TaskInfo> tasks, CancellationToken token, int pageGeneration)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (token.IsCancellationRequested ||
                pageGeneration != _taskPageLoadGeneration ||
                !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_sub, "Task Scheduler", StringComparison.Ordinal))
                return;

            var perf = System.Diagnostics.Stopwatch.StartNew();
            var source = GetTaskRows(tasks);
            list.ItemsSource = source;
            info.Text = TaskSummary(source);
            LogService.Info("performance", $"TASK_DEFERRED_POPULATE rows={source.Length} uiMs={perf.ElapsedMilliseconds}");
        });
    }

    private async Task PopulateTaskRowsDeferredAsync(ListView list, TextBlock info, CancellationToken token, int pageGeneration, bool forceRefresh = false)
    {
        try
        {
            var service = new TaskSchedulerService();
            IReadOnlyList<TaskInfo>? tasks = null;
            IReadOnlyList<TaskInfo>? queuedWarmSnapshot = null;

            if (!forceRefresh)
            {
                bool hydrated = await TaskSchedulerService.TryWarmBasicDisplaySnapshotAsync(token).ConfigureAwait(false);
                tasks = TaskSchedulerService.TryGetBasicFreshSnapshot();
                if (hydrated && tasks != null)
                {
                    queuedWarmSnapshot = tasks;
                    QueueTaskRowsApply(list, info, tasks, token, pageGeneration);
                }

                if (TaskSchedulerService.NeedsBasicBackgroundRefresh)
                    tasks = await service.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
            }
            else
            {
                tasks = await service.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
            }

            // If warm hydration produced no snapshot, let the service decide whether its
            // in-memory cache is still usable before forcing another COM enumeration.
            tasks ??= await service.GetBasicAsync(forceRefresh: false, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // Warm snapshot has already been queued: avoid a second identical UI
            // ItemsSource rebind and summary traversal unless refresh changed it.
            if (!ReferenceEquals(tasks, queuedWarmSnapshot))
                QueueTaskRowsApply(list, info, tasks, token, pageGeneration);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("tasks", "Deferred task inventory failed", ex);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    pageGeneration != _taskPageLoadGeneration ||
                    !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(_sub, "Task Scheduler", StringComparison.Ordinal))
                    return;
                list.ItemsSource = Array.Empty<TaskRowViewModel>();
                info.Text = "Task Scheduler se nepodařilo načíst. Použij Obnovit pro nový pokus.";
                ShowActionFeedback("Task Scheduler", ActionFeedbackKind.Failed, ex.Message);
            });
        }
    }

    private void OnTaskRowChanged(TaskRowViewModel vm, bool enabled) =>
        SafeTaskService.Forget(ChangeTaskRowAsync(vm, enabled), "tasks", "Virtual task change");

    private async Task ChangeTaskRowAsync(TaskRowViewModel vm, bool enabled)
    {
        bool original = vm.Source.Enabled;
        if (!enabled && !TaskSafetyService.CanDisable(vm.Source.Path))
        {
            vm.Confirm(original);
            await ShowMessageAsync("Úloha je chráněná", TaskSafetyService.Classify(vm.Source.Path).Reason);
            return;
        }
        if (!await ShowStyledConfirmAsync(enabled ? "Zapnout úlohu?" : "Vypnout úlohu?",
            vm.Source.Path, "Použít", "Zrušit", "Task Scheduler"))
        {
            vm.Confirm(original);
            return;
        }
        try
        {
            var scheduler = new TaskSchedulerService();
            await scheduler.SetEnabledAsync(vm.Source.Path, enabled);
            vm.Confirm(enabled);
            ShowActionFeedback(vm.Source.Name, ActionFeedbackKind.Verified,
                enabled ? "Úloha je zapnutá a stav byl ověřen." : "Úloha je vypnutá a stav byl ověřen.");
        }
        catch (Exception ex)
        {
            vm.Confirm(original);
            ShowActionFeedback(vm.Source.Name, ActionFeedbackKind.Failed, ex.Message);
            await ShowMessageAsync("Task Scheduler", ex.Message);
        }
    }
}
