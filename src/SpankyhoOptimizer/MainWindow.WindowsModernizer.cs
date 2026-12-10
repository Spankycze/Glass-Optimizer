using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void BuildWindowsModernizerStartupPanel(CancellationToken token)
    {
        var (generation, host, status) = BuildWindowsModernizerShellPhase();
        SafeTaskService.Forget(Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            WindowsModernizerSnapshot state = await Task.Run(
                WindowsModernizerService.ReadSnapshot,
                token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            LogService.Info("performance", $"STARTUP_MODERNIZER_DEFERRED_READ ms={sw.ElapsedMilliseconds}");
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "startup" ||
                    host.Parent == null) return;
                status.Text = $"Zpoždění Startu={(state.StartupDelayOff ? "0 ms" : "Výchozí")} • Spotify odklad={(state.SpotifyDelayed ? "ON" : "OFF")}";
            });
        }, token), "startup", "Startup modernizer state");
    }

    private void BuildWindowsModernizerVendorPanel(CancellationToken token)
    {
        BuildWindowsModernizerVendorPanelPhase(token);
    }

    private void BuildWindowsModernizerStoragePanel(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = "Analýza a Retrim běží jen na dostupných pevných discích.",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        host.Children.Add(actions);
        host.Children.Add(status);
        ContentStack.Children.Add(BuildSectionSurface(
            "storage",
            "Údržba NVMe / SSD",
            "Analýza • Windows Retrim • bez vypínání ochrany zápisové cache",
            host));

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "storage" ||
                host.Parent == null ||
                actions.Children.Count > 0) return;
            var deferred = System.Diagnostics.Stopwatch.StartNew();
            actions.Children.Add(QuickButton("Analyzovat disky", async () =>
            {
                try
                {
                    status.Text = "Analyzuji pevné disky…";
                    status.Text = await WindowsModernizerService.AnalyzeFixedDrivesAsync(_windowLifetimeCts.Token);
                    ShowActionFeedback("Analýza úložiště", ActionFeedbackKind.Info, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Analýza úložiště", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
            actions.Children.Add(PrimaryQuickButton("Retrim SSD/NVMe", async () =>
            {
                if (!await ShowStyledConfirmAsync(
                        "Retrim SSD/NVMe",
                        "Spustit Windows retrim na všech dostupných fixed drives? Nejde o klasickou defragmentaci SSD.",
                        "Retrim", "Zrušit", "Storage"))
                    return;
                try
                {
                    status.Text = "Probíhá retrim…";
                    status.Text = await WindowsModernizerService.RetrimFixedDrivesAsync(_windowLifetimeCts.Token);
                    SystemInsightService.InvalidateStorage(
                        preserveStableDriverMetadata: true,
                        invalidateTemperatures: false,
                        invalidateTrim: true);
                    ShowActionFeedback("Retrim", ActionFeedbackKind.Applied, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Retrim", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
        });
    }

}
