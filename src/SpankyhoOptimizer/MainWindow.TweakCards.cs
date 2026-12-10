using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{


    // Guard the confirmation AND the actual Windows apply as one operation.
    // The progress-dialog gate alone begins too late: two quick clicks
    // could otherwise open duplicate confirmations for the same batch.
    private int _tweakApplyInProgress;


    private async Task ApplyClickCoreAsync()
    {
        if (Interlocked.Exchange(ref _tweakApplyInProgress, 1) != 0)
            return;
        try
        {
            var (applyHandled, dirty, readOnlyList, originalSelection) = await ApplyTweakBatchPhaseAsync();
            if (applyHandled) return;
            Exception? finalReadBackError = await ApplyTweakReadbackPhaseAsync(dirty, originalSelection);

        if (dirty.Any(x => x.Section == "storage")) InvalidateStoragePageCache();
        if (dirty.Any(x => x.Section == "memory")) InvalidateMemoryRecommendedPanel();
        if (dirty.Any(x => x.Section == "defender")) InvalidateDefenderPageCache();
        if (dirty.Any(x => x.Section == "components")) InvalidateComponentsPageCache();
        if (dirty.Any(x => x.Section is "memory" or "system")) MemoryStateService.Invalidate();
        RefreshCards(force: true);
        QueueDirtyStateRefresh();
        if (readOnlyList.Count > 0)
        {
            ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed, "Některé změny Windows po aplikaci nepotvrdil.");
            await ShowTweakApplyFailureAsync(readOnlyList);
            return;
        }
        if (finalReadBackError != null)
        {
            // A backend returning no errors is NOT proof of success when the
            // independent native readback could not confirm actual state.
            ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                "Změny mohly proběhnout, ale jejich konečný stav nebyl ověřen.");
            await ShowMessageAsync("Nelze potvrdit stav Windows",
                "Kontrola po použití změn se nepodařila. " +
                "Neopakuj aplikaci naslepo; nejprve znovu načti skutečný stav. " +
                finalReadBackError.GetBaseException().Message);
            return;
        }
        bool restartRequired = dirty.Any((TweakDefinition x) => x.RestartRequired);
        ShowActionFeedback("Tweaky", restartRequired ? ActionFeedbackKind.RestartRequired : ActionFeedbackKind.Verified, $"{dirty.Count} změn bylo ověřeno.");
        await ShowMessageAsync("Hotovo", restartRequired ? "Změny byly aplikovány a ověřeny. Některé vyžadují restart Windows." : "Změny byly aplikovány a ověřeny.");
        }
        finally
        {
            Interlocked.Exchange(ref _tweakApplyInProgress, 0);
        }
    }


}
