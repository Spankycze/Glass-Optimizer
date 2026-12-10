using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildMtuOptimizerPanelCorePhase(StackPanel host, int generation, TextBlock status, Button restoreButton, Grid packetHost, StackPanel controlsHost, long shellMs)
    {
        LogService.Info("performance", $"MTU_UI_DEFERRED staged=true shellMs={shellMs}");

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "network" || !ReferenceEquals(_networkMtuStatus, status) || host.Parent == null || controlsHost.Children.Count > 0)
                return;

            var controlsSw = System.Diagnostics.Stopwatch.StartNew();
            var primary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            primary.Children.Add(PrimaryQuickButton("Najít nejlepší MTU", () => AutoOptimizeMtuAsync(status)));
            primary.Children.Add(QuickButton("Obnovit stav", () => RefreshMtuStatusAsync(status)));
            primary.Children.Add(restoreButton);
            controlsHost.Children.Add(primary);

            var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            presets.Children.Add(new TextBlock { Text = "Rychlé hodnoty:", Foreground = TextSecondaryBrush(), VerticalAlignment = VerticalAlignment.Center });
            foreach (int mtu in new[] { 1500, 1492, 1400 })
            {
                int captured = mtu;
                presets.Children.Add(QuickButton(captured.ToString(), () => ApplyMtuPresetAsync(captured, false, status)));
            }
            controlsHost.Children.Add(presets);

            var custom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var input = new TextBox { Width = 100, PlaceholderText = "Vlastní MTU", Text = "1500" };
            var ipv6 = new CheckBox { Content = "Také IPv6", VerticalAlignment = VerticalAlignment.Center };
            custom.Children.Add(input);
            custom.Children.Add(ipv6);
            custom.Children.Add(QuickButton("Použít", async () =>
            {
                if (!int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                {
                    await ShowMessageAsync("MTU Optimizer", "Zadej platnou číselnou hodnotu MTU.");
                    return;
                }
                await ApplyMtuPresetAsync(value, ipv6.IsChecked == true, status);
            }));
            controlsHost.Children.Add(custom);
            LogService.Info("performance", $"MTU_CONTROLS_DEFERRED ms={controlsSw.ElapsedMilliseconds}");
        });

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "network" || !ReferenceEquals(_networkMtuStatus, status) || host.Parent == null || packetHost.Children.Count > 0)
                return;
            var graphicSw = System.Diagnostics.Stopwatch.StartNew();
            packetHost.Children.Add(BuildMtuPacketGraphic());
            LogService.Info("performance", $"MTU_PACKET_GRAPHIC_DEFERRED ms={graphicSw.ElapsedMilliseconds}");
        });

        SafeTaskService.Forget(RefreshMtuStatusAsync(status, generation), "network", "MTU status");
    }
}
