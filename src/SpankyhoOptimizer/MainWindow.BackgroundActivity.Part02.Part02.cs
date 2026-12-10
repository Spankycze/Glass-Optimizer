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
    private void RenderBackgroundActivityPanel(
        StackPanel host,
        IReadOnlyList<StartupEntry> startup,
        IReadOnlyList<BackgroundActivityState> states,
        CancellationToken token,
        long scanMs,
        int generation,
        bool runningOnly)
    {
        host.Children.Clear();

        int refreshSourceScan = host.Tag is int currentScan ? currentScan : -1;
        host.Children.Add(QuickButton("Obnovit procesy", () =>
            RefreshBackgroundActivityFromUiAsync(host, startup, refreshSourceScan)));

        // Filtering never changes process measurements or preferences.
        // Preserve all WinUI cards/buttons: only toggle visibility in place.
        bool showRunningOnly = runningOnly;
        TextBlock? noRunningNotice = null;
        Button? filterButton = null;
        filterButton = QuickButton(showRunningOnly ? "Zobrazit všechny" : "Jen běžící", () =>
        {
            if (_section != "startup" ||
                !ReferenceEquals(_backgroundActivityExpander?.Content, host))
                return Task.CompletedTask;
            showRunningOnly = !showRunningOnly;
            _backgroundActivityRunningOnly = showRunningOnly;
            // QuickButton restores its content after the click task completes.
            // Queue the new label after that shared action wrapper unwinds.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    if (filterButton != null && filterButton.Parent != null)
                        filterButton.Content = showRunningOnly ? "Zobrazit všechny" : "Jen běžící";
                });
            foreach (UIElement child in host.Children)
            {
                if (child is Border { Tag: BackgroundActivityState entry } card)
                    card.Visibility = showRunningOnly && entry.ProcessCount == 0
                        ? Visibility.Collapsed : Visibility.Visible;
            }
            if (noRunningNotice != null)
                noRunningNotice.Visibility = showRunningOnly ? Visibility.Visible : Visibility.Collapsed;
            return Task.CompletedTask;
        });
        host.Children.Add(filterButton);

        int liveProcesses = 0;
        double trackedRamMb = 0;
        foreach (var state in states)
        {
            liveProcesses += state.ProcessCount;
            trackedRamMb += state.WorkingSetMb;
        }
        host.Children.Add(new TextBlock
        {
            Text = $"Sken {scanMs} ms • sledováno {states.Count} aplikací • {liveProcesses} procesů • RAM {trackedRamMb:0} MB (součet sledovaných)",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        if (states.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Text = "Žádná sledovaná background aplikace neběží ani nemá aktivní startup položku.",
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        if (liveProcesses == 0)
        {
            noRunningNotice = new TextBlock
            {
                Text = "Momentálně neběží žádná sledovaná aplikace.",
                Foreground = TextSecondaryBrush(),
                Visibility = showRunningOnly ? Visibility.Visible : Visibility.Collapsed
            };
            host.Children.Add(noRunningNotice);
        }

        // Manual process/startup actions also require this exact snapshot
        // after the user confirmation dialog. A newer scan invalidates the
        // old card's process count and startup inventory.
        int renderedScan = host.Tag is int scan ? scan : -1;
        foreach (var state in states)
        {
            string current =
                $"{state.ProcessCount} proc. • {state.WorkingSetMb:0} MB • CPU {state.CpuSeconds:0.0}s • startup {state.EnabledStartupMatches}/{state.TotalStartupMatches}";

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
                () => SaveBackgroundPreferenceFromUiAsync(host, card, startup, states,
                    state.Key, state.Label, BackgroundAppPreference.Keep,
                    token, scanMs, generation, runningOnly, renderedScan)));
            preference.Children.Add(QuickButton(
                state.Preference == BackgroundAppPreference.Unused ? "Nepoužívám ✓" : "Nepoužívám",
                () => SaveBackgroundPreferenceFromUiAsync(host, card, startup, states,
                    state.Key, state.Label, BackgroundAppPreference.Unused,
                    token, scanMs, generation, runningOnly, renderedScan)));
            preference.Children.Add(QuickButton("Reset volby", () =>
                SaveBackgroundPreferenceFromUiAsync(host, card, startup, states,
                    state.Key, state.Label, BackgroundAppPreference.Unknown,
                    token, scanMs, generation, runningOnly, renderedScan)));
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
                            !ReferenceEquals(_backgroundActivityExpander?.Content, host) ||
                            !CanActOnBackgroundScan(renderedScan, host.Tag, viewActive: true) ||
                            !IsCurrentBackgroundActivityCard(host, card)) return;
                        if (!await ShowStyledConfirmAsync(
                            "Vypnout automatické spouštění?",
                            $"Zakázat {state.EnabledStartupMatches} položek pro {state.Label} po startu Windows? Běžící procesy se tím neukončí.",
                            "Vypnout autostart", "Zrušit", "Po spuštění")) return;
                        if (actionToken.IsCancellationRequested ||
                            actionGeneration != _navigationGeneration ||
                            _section != "startup" ||
                            !CanActOnBackgroundScan(renderedScan, host.Tag,
                                ReferenceEquals(_backgroundActivityExpander?.Content, host) &&
                                host.Parent != null) ||
                            !IsCurrentBackgroundActivityCard(host, card))
                            return;
                        int changed = await BackgroundActivityService.DisableStartupMatchesAsync(
                            state.Key, startup, actionToken);
                        // Invalidate even after leaving the page: the service may
                        // have changed Startup entries before cancellation.
                        InvalidateStartupPageCache();
                        if (actionToken.IsCancellationRequested || _section != "startup") return;
                        ShowActionFeedback(
                            state.Label,
                            changed > 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                            changed > 0
                                ? $"Vypnuto startup položek: {changed}."
                                : "Nebyla nalezena žádná aktivní startup položka k vypnutí.");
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
                            !ReferenceEquals(_backgroundActivityExpander?.Content, host) ||
                            !CanActOnBackgroundScan(renderedScan, host.Tag, viewActive: true) ||
                            !IsCurrentBackgroundActivityCard(host, card)) return;
                        if (!await ShowStyledConfirmAsync(
                            "Ukončit běžící aplikaci?",
                            $"Ukončit až {state.ProcessCount} procesů aplikace {state.Label}? Neuložená práce může být ztracena.",
                            "Ukončit procesy", "Zrušit", "Background Activity")) return;
                        if (actionToken.IsCancellationRequested ||
                            actionGeneration != _navigationGeneration ||
                            _section != "startup" ||
                            !CanActOnBackgroundScan(renderedScan, host.Tag,
                                ReferenceEquals(_backgroundActivityExpander?.Content, host) &&
                                host.Parent != null) ||
                            !IsCurrentBackgroundActivityCard(host, card))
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
                            host, startup, actionGeneration, actionToken,
                            _backgroundActivityRunningOnly);
                    }));
                }

                if (actions.Children.Count > 0)
                    card.Children.Add(actions);
            }

            host.Children.Add(new Border
            {
                Tag = state,
                Visibility = showRunningOnly && state.ProcessCount == 0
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
