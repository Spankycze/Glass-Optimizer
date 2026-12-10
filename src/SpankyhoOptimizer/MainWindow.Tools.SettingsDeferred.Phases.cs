using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<bool> BuildDeferredSettingsStage0Async(StackPanel root, int generation)
    {
    if (_settingsDeferredStage == 0)
    {
        if (!await RunLowPrioritySettingsStageAsync("glass-motion", root, generation, () =>
        {
            BuildDeferredSettingsGlassUiPhase(root);
        }).ConfigureAwait(false)) return true;
        _settingsDeferredStage = 1;
    }
        return false;
    }

    private async Task<bool> BuildDeferredSettingsStage1Async(StackPanel root, int generation)
    {
    if (_settingsDeferredStage == 1)
    {
        if (!await RunLowPrioritySettingsStageAsync("safety", root, generation, () =>
        {
            var safety = new StackPanel { Spacing = 8 };
            safety.Children.Add(new TextBlock { Text = CrashLoopGuardService.SafeMode ? "Nouzový režim je aktivní pro tento běh." : "Normální režim. Rizikové subsystémy používají izolované pomocné procesy.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
            var safetyActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            safetyActions.Children.Add(QuickButton("Restart do nouzového režimu", () => { SafeModeLauncherService.RestartInSafeMode(); return Task.CompletedTask; }));
            safety.Children.Add(safetyActions);

            // Registry are managed by ONE switch in AI Runtime. Keeping
            // seven more switches here meant two competing places to edit
            // the same consent. NIC settings stay in the Network section.
            safety.Children.Add(new TextBlock
            {
                Text = "Automatické hlídání výchozích registrů spravuje jeden přepínač v AI Runtime. Případnou ruční opravu (UAC) najdeš tamtéž.",
                Foreground = TextSecondaryBrush(),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            });
            safety.Children.Add(QuickButton("Otevřít AI Runtime", () => ShowSectionAsync("ai-runtime")));
            safety.Children.Add(QuickButton("Síť a Green Ethernet", () => ShowSectionAsync("network")));
            root.Children.Add(BuildSectionSurface("settings", "Stabilita a obnova", "Nouzový režim a ochrana proti problémům při startu", safety));
        })) return true;
        _settingsDeferredStage = 2;
    }
        return false;
    }

    private async Task<bool> BuildDeferredSettingsStage2Async(StackPanel root, int generation)
    {
    if (_settingsDeferredStage == 2)
    {
        if (!await RunLowPrioritySettingsStageAsync("tail", root, generation, () =>
        {
            root.Children.Add(ActionCard("Aplikace po spuštění", "Otevře systémovou správu aplikací po spuštění.", "Otevřít", () => { ProcessRunner.Open("ms-settings:startupapps"); return Task.CompletedTask; }));

        })) return true;
        _settingsDeferredStage = 3;
    }
        return false;
    }

}

