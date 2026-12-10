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

    private StackPanel BuildBackgroundRenderCardHead(BackgroundRenderState render, BackgroundActivityState state, int renderedScan)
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
        return card;
    }

    private void BuildBackgroundRenderCardActions(BackgroundRenderState render, BackgroundActivityState state, StackPanel card, int renderedScan)
    {
        BuildBackgroundRenderCardActionsPhase(render, state, card, renderedScan);
    }
}

