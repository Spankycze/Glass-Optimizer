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

    private async Task PopulateTaskRowsDeferredAsyncPhase(ListView list, TextBlock info, CancellationToken token, int pageGeneration, bool forceRefresh = false)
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
}

