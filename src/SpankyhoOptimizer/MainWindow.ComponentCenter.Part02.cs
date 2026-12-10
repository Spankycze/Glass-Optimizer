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
        await LoadManagedServiceStatusAsyncPhase(host, token, generation);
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
        return BuildTaskManagerPageAsyncPhase(token, pageGeneration, perf, tasks, snapshotMs, source, list, listEndMs, listMs, recommended, recommendedEndMs, actions, actionsEndMs, summary);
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
        await PopulateTaskRowsDeferredAsyncPhase(list, info, token, pageGeneration, forceRefresh);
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
