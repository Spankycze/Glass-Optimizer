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

    private void BuildBackgroundRenderCards(BackgroundRenderState render)
    {
        // Manual process/render.Startup actions also require this exact snapshot
        // after the user confirmation dialog. A newer scan invalidates the
        // old card's process count and render.Startup inventory.
        int renderedScan = render.Host.Tag is int scan ? scan : -1;
        foreach (var state in render.States)
        {
            string current =
                $"{state.ProcessCount} proc. • {state.WorkingSetMb:0} MB • CPU {state.CpuSeconds:0.0}s • render.Startup {state.EnabledStartupMatches}/{state.TotalStartupMatches}";

            string recommended = state.Preference switch
            {
                BackgroundAppPreference.Keep => "PONECHAT — označeno Používám",
                BackgroundAppPreference.Unused => state.EnabledStartupMatches > 0 || state.ProcessCount > 0
                    ? "VYPNOUT / ukončit podle potřeby"
                    : "OK — nepoužívané a neběží",
                _ => "Vyber Používám / Nepoužívám"
            };

            OptimizationAdvisorKind kind = state.Preference switch
            {
                BackgroundAppPreference.Keep => OptimizationAdvisorKind.Ok,
                BackgroundAppPreference.Unused when state.EnabledStartupMatches > 0 || state.ProcessCount > 0
                    => OptimizationAdvisorKind.Recommended,
                BackgroundAppPreference.Unused => OptimizationAdvisorKind.Ok,
                _ => OptimizationAdvisorKind.Info
            };

            var card = new StackPanel { Spacing = 7 };
            card.Children.Add(BuildOptimizationAdvisorRow(
                state.Label,
                current,
                recommended,
                "Doporučení vychází z toho, zda aplikaci skutečně používáš; Optimizer nevypíná background aplikace plošně.",
                kind));

            var preference = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7
            };
            preference.Children.Add(QuickButton(
                state.Preference == BackgroundAppPreference.Keep ? "Používám ✓" : "Používám",
                () => SaveBackgroundPreferenceFromUiAsync(render.Host, card, render.Startup, render.States,
                    state.Key, state.Label, BackgroundAppPreference.Keep,
                    render.Token, render.ScanMs, render.Generation, render.RunningOnly, renderedScan)));
            preference.Children.Add(QuickButton(
                state.Preference == BackgroundAppPreference.Unused ? "Nepoužívám ✓" : "Nepoužívám",
                () => SaveBackgroundPreferenceFromUiAsync(render.Host, card, render.Startup, render.States,
                    state.Key, state.Label, BackgroundAppPreference.Unused,
                    render.Token, render.ScanMs, render.Generation, render.RunningOnly, renderedScan)));
            preference.Children.Add(QuickButton("Reset volby", () =>
                SaveBackgroundPreferenceFromUiAsync(render.Host, card, render.Startup, render.States,
                    state.Key, state.Label, BackgroundAppPreference.Unknown,
                    render.Token, render.ScanMs, render.Generation, render.RunningOnly, renderedScan)));
            card.Children.Add(preference);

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

            render.Host.Children.Add(new Border
            {
                Tag = state,
                Visibility = render.ShowRunningOnly && state.ProcessCount == 0
                    ? Visibility.Collapsed : Visibility.Visible,
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Child = card
            });
        }
    }
}

