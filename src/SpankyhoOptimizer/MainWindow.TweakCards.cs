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
        List<TweakDefinition> selectedCatalog = _tweaks;
        int confirmationGeneration = _navigationGeneration;
        var dirty = selectedCatalog.Where(x => x.IsDirty).ToList();
        if (dirty.Count == 0) return;
        var originalSelection = dirty
            .Select(x => (Tweak: x, x.Pending, x.Current)).ToArray();

        // A confirmation may be open while a background Windows refresh or
        // navigation changes the models. Never apply a DIFFERENT batch from
        // the one the user reviewed.
        bool SelectionStillCurrent() =>
            confirmationGeneration == _navigationGeneration &&
            ReferenceEquals(_tweaks, selectedCatalog) &&
            selectedCatalog.Count(x => x.IsDirty) == originalSelection.Length &&
            originalSelection.All(x =>
                x.Tweak.IsLoaded && !x.Tweak.IsBusy && x.Tweak.IsDirty &&
                x.Tweak.Pending == x.Pending && x.Tweak.Current == x.Current);

        if (!await ShowTweakApplyConfirmationAsync(dirty)) return;
        if (!SelectionStillCurrent())
        {
            ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                "Výběr změn se mezitím změnil. Zkontroluj jej a potvrď znovu.");
            return;
        }
        if (dirty.Any(x => x.RestartRequired || x.Risk == TweakRisk.Advanced))
        {
            await WarnIfRollbackUnavailableAsync("Spankyho Optimizer - tweak batch", "Tweaky");
            if (!SelectionStillCurrent())
            {
                ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                    "Stav změn se mezitím změnil. Potvrď aktuální výběr znovu.");
                return;
            }
        }
        var progressResult = await RunCancellableWithProgressAsync(
            "Aplikuji tweaky",
            $"Provádím a ověřuji {dirty.Count} vybraných změn…",
            progressToken => _engine.ApplyAsync(dirty, progressToken),
            result => result.Count == 0,
            result => result.Count == 0 ? string.Empty : string.Join(" • ", result.Take(2)));
        if (!progressResult.Completed)
        {
            LogService.Info("tweaks", $"Global apply cancelled by user. requested={dirty.Count}");
            bool stateRechecked = await ReconcileCancelledApplyAsync(dirty, "global");
            RefreshCards(force: true);
            QueueDirtyStateRefresh();
            if (!stateRechecked && confirmationGeneration == _navigationGeneration &&
                ReferenceEquals(_tweaks, selectedCatalog))
                ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                    "Dávka byla přerušena, ale skutečný stav některých položek se nepodařilo ověřit.");
            return;
        }
        IReadOnlyList<string> readOnlyList = progressResult.Result;
        Exception? finalReadBackError = null;
        try
        {
            // Read the real Windows state after Apply, without discarding a
            // NEW Pending choice staged while the native batch was in flight.
            // DetectAsync reconciles an unchanged Pending with actual state;
            // a newer dirty choice stays staged for the user's next Apply.
            var immediateReadBack = dirty.Where(x => !x.RestartRequired).ToArray();
            if (immediateReadBack.Length > 0)
            {
                await _engine.DetectAsync(immediateReadBack);
                if (immediateReadBack.Any(x => !x.IsLoaded))
                    finalReadBackError = new InvalidOperationException(
                        "U některých změn nelze načíst skutečný stav Windows.");
                else
                {
                    // Re-detection can succeed but still find that Windows
                    // reverted a value after the engine's own verification.
                    // Compare with the USER-CONFIRMED expected values, not
                    // Pending (which a detect pass intentionally refreshes).
                    var mismatches = originalSelection
                        .Where(x => !x.Tweak.RestartRequired &&
                                    x.Tweak.Current != x.Pending)
                        .Select(x => x.Tweak.Name).Take(3).ToArray();
                    if (mismatches.Length != 0)
                        finalReadBackError = new InvalidOperationException(
                            "Windows nepotvrdil požadované hodnoty: " +
                            string.Join(", ", mismatches));
                }
            }
        }
        catch (Exception ex)
        {
            finalReadBackError = ex;
            LogService.Error("tweaks", "Post-apply final detect failed", ex);
        }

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
