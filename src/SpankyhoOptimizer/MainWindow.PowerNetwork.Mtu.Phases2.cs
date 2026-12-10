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

    private void BuildMtuOptimizerPanelCorePhase2(StackPanel host, int generation)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var body = new StackPanel { Spacing = 11 };
        var status = new TextBlock
        {
            Text = "Načítám aktuální MTU…",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        _networkMtuStatus = status;
        var restoreButton = QuickButton("Vrátit původní", () => RestoreOriginalMtuAsync(status));
        restoreButton.Visibility = Visibility.Collapsed;
        status.Tag = restoreButton;
        body.Children.Add(status);
        var packetHost = new Grid { MinHeight = 62 };
        body.Children.Add(packetHost);
        body.Children.Add(new TextBlock
        {
            Text = "MTU mění pouze velikost packetu na aktivním adaptéru. DNS se touto operací nikdy nemění.",
            FontSize = 10.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var controlsHost = new StackPanel { Spacing = 8 };
        body.Children.Add(controlsHost);

        body.Children.Add(new TextBlock
        {
            Text = "Automatika otestuje více internetových cílů pomocí DF ping, najde nejvyšší stabilní MTU a před změnou ukáže doporučení. VPN, tunely a virtuální adaptéry se ignorují.",
            Foreground = TextSecondaryBrush(),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        });

        host.Children.Add(BuildSectionSurface("network", "MTU Optimizer", "Aktuální stav • automatická detekce • ověření • obnova", body));
        long shellMs = perf.ElapsedMilliseconds;
        BuildMtuOptimizerPanelCorePhase(host, generation, status, restoreButton, packetHost, controlsHost, shellMs);
    }
}

