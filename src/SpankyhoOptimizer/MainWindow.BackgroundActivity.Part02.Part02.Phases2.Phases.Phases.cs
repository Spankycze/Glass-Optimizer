using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildBackgroundRenderCardActionsPhase(BackgroundRenderState render, BackgroundActivityState state, StackPanel card, int renderedScan)
    {
        if (state.Preference == BackgroundAppPreference.Unused)
        {
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7
            };

            if (state.EnabledStartupMatches > 0)
            {
                actions.Children.Add(PrimaryQuickButton("Vypnout autostart", async () =>
                {
                    CancellationToken actionToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
                    int actionGeneration = _navigationGeneration;
                    if (actionToken.IsCancellationRequested || _section != "startup" ||
                        !ReferenceEquals(_backgroundActivityExpander?.Content, render.Host) ||
                        !CanActOnBackgroundScan(renderedScan, render.Host.Tag, viewActive: true) ||
                        !IsCurrentBackgroundActivityCard(render.Host, card)) return;
                    if (!await ShowStyledConfirmAsync(
                        "Vypnout automatické spouštění?",
                        $"Zakázat {state.EnabledStartupMatches} položek pro {state.Label} po startu Windows? Běžící procesy se tím neukončí.",
                        "Vypnout autostart", "Zrušit", "Po spuštění")) return;
                    if (actionToken.IsCancellationRequested ||
                        actionGeneration != _navigationGeneration ||
                        _section != "startup" ||
                        !CanActOnBackgroundScan(renderedScan, render.Host.Tag,
                            ReferenceEquals(_backgroundActivityExpander?.Content, render.Host) &&
                            render.Host.Parent != null) ||
                        !IsCurrentBackgroundActivityCard(render.Host, card))
                        return;
                    int changed = await BackgroundActivityService.DisableStartupMatchesAsync(
                        state.Key, render.Startup, actionToken);
                    // Invalidate even after leaving the page: the service may
                    // have changed Startup entries before cancellation.
                    InvalidateStartupPageCache();
                    if (actionToken.IsCancellationRequested || _section != "startup") return;
                    ShowActionFeedback(
                        state.Label,
                        changed > 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                        changed > 0
                            ? $"Vypnuto render.Startup položek: {changed}."
                            : "Nebyla nalezena žádná aktivní render.Startup položka k vypnutí.");
                    await ShowSectionAsync("startup");
                }));
            }

            if (state.ProcessCount > 0)
            {
                actions.Children.Add(QuickButton("Ukončit teď", async () =>
                {
                    CancellationToken actionToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
                    int actionGeneration = _navigationGeneration;
                    if (actionToken.IsCancellationRequested || _section != "startup" ||
                        !ReferenceEquals(_backgroundActivityExpander?.Content, render.Host) ||
                        !CanActOnBackgroundScan(renderedScan, render.Host.Tag, viewActive: true) ||
                        !IsCurrentBackgroundActivityCard(render.Host, card)) return;
                    if (!await ShowStyledConfirmAsync(
                        "Ukončit běžící aplikaci?",
                        $"Ukončit až {state.ProcessCount} procesů aplikace {state.Label}? Neuložená práce může být ztracena.",
                        "Ukončit procesy", "Zrušit", "Background Activity")) return;
                    if (actionToken.IsCancellationRequested ||
                        actionGeneration != _navigationGeneration ||
                        _section != "startup" ||
                        !CanActOnBackgroundScan(renderedScan, render.Host.Tag,
                            ReferenceEquals(_backgroundActivityExpander?.Content, render.Host) &&
                            render.Host.Parent != null) ||
                        !IsCurrentBackgroundActivityCard(render.Host, card))
                        return;
                    int stopped = await BackgroundActivityService.StopProcessesAsync(
                        state.Key, actionToken);
                    if (actionToken.IsCancellationRequested ||
                        actionGeneration != _navigationGeneration || _section != "startup") return;
                    ShowActionFeedback(
                        state.Label,
                        stopped > 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                        stopped > 0
                            ? $"Ukončeno procesů: {stopped}."
                            : "Neběží žádný proces, který by bylo potřeba ukončit.");
                    _backgroundActivityLoadedAt = default;
                    await LoadBackgroundActivityPanelAsync(
                        render.Host, render.Startup, actionGeneration, actionToken,
                        _backgroundActivityRunningOnly);
                }));
            }

            if (actions.Children.Count > 0)
                card.Children.Add(actions);
        }
    }
}

