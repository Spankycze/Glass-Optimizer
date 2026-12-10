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

    private async Task<(bool Handled, List<TweakDefinition> Dirty, IReadOnlyList<string> ReadOnlyList, (TweakDefinition Tweak, bool Pending, bool Current)[] OriginalSelection)> ApplyTweakBatchPhaseAsync()
    {
        List<TweakDefinition> selectedCatalog = _tweaks;
        int confirmationGeneration = _navigationGeneration;
        var dirty = selectedCatalog.Where(x => x.IsDirty).ToList();
        if (dirty.Count == 0) return (true, dirty, null!, null!);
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

        if (!await ShowTweakApplyConfirmationAsync(dirty)) return (true, dirty, null!, originalSelection);
        if (!SelectionStillCurrent())
        {
            ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                "Výběr změn se mezitím změnil. Zkontroluj jej a potvrď znovu.");
            return (true, dirty, null!, originalSelection);
        }
        if (dirty.Any(x => x.RestartRequired || x.Risk == TweakRisk.Advanced))
        {
            await WarnIfRollbackUnavailableAsync("Spankyho Optimizer - tweak batch", "Tweaky");
            if (!SelectionStillCurrent())
            {
                ShowActionFeedback("Tweaky", ActionFeedbackKind.Failed,
                    "Stav změn se mezitím změnil. Potvrď aktuální výběr znovu.");
                return (true, dirty, null!, originalSelection);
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
            return (true, dirty, null!, originalSelection);
        }
        IReadOnlyList<string> readOnlyList = progressResult.Result;
        return (false, dirty, readOnlyList, originalSelection);
    }

    private async Task<Exception?> ApplyTweakReadbackPhaseAsync(List<TweakDefinition> dirty, (TweakDefinition Tweak, bool Pending, bool Current)[] originalSelection)
    {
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
        return finalReadBackError;
    }
}

