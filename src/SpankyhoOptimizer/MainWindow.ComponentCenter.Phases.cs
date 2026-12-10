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

    private async Task ApplyTaskRecommendedPresetAsyncPhase(TweakDefinition[] tweaks, int appliedCount, int preservedPendingCount, (bool Completed, System.Collections.Generic.IReadOnlyList<string> Result) progressResult)
    {
        if (!progressResult.Completed)
        {
            LogService.Info("tasks", "Task Scheduler Recommended cancelled by user.");
            bool verified = await ReconcileCancelledApplyAsync(
                tweaks, "components:Task Scheduler Recommended");
            TaskSchedulerService.InvalidateCache();
            InvalidateComponentsPageCache("Task Scheduler");
            RefreshCards(force: true);
            QueueDirtyStateRefresh();
            if (!verified && _section == "components")
                ShowActionFeedback("Task Scheduler", ActionFeedbackKind.Failed,
                    "Dávka byla přerušena; stav naplánovaných úloh nelze spolehlivě potvrdit.");
            if (_section == "components")
                await ShowSectionAsync("components");
            return;
        }
        var errors = progressResult.Result;
        if (appliedCount > 0)
        {
            // No-op Recommended must not throw away the cached task page
            // or trigger a new native scheduler enumeration.
            TaskSchedulerService.InvalidateCache();
            InvalidateComponentsPageCache("Task Scheduler");
        }
        string resultMessage = appliedCount == 0
            ? "Žádná nová doporučená úloha nevyžadovala změnu."
            : $"Doporučené nastavení bylo ověřeno pro {appliedCount} úloh.";
        if (preservedPendingCount > 0)
            resultMessage += $" Rozpracovaných voleb ponecháno: {preservedPendingCount}.";
        ShowActionFeedback("Task Scheduler",
            errors.Count != 0 ? ActionFeedbackKind.Failed
                : appliedCount == 0 ? ActionFeedbackKind.Info : ActionFeedbackKind.Verified,
            errors.Count == 0 ? resultMessage : string.Join(" • ", errors));
        if (appliedCount > 0 && _section == "components")
            await ShowSectionAsync("components");
    }
}
