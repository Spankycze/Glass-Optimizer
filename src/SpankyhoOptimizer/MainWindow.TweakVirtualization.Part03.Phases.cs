using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private UIElement BuildVirtualSectionDashboardBuildPhase(string section, int total, int recommended, int loaded, int active, int groups)
    {
        string title = section == "privacy" ? "Privacy & Security" : "System Tweaks";
        string subtitle = section == "privacy"
            ? "Recommended privacy nastavení seskupené podle oblasti. Všechny skupiny jsou rovnou dostupné."
            : "Systémové tweaky po kategoriích. Všechny skupiny jsou přehledně rozbalené.";

        var root = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        root.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        var readBackMetric = BuildDashboardMetric(
            "Read-back",
            $"{loaded}/{total}",
            loaded < total ? "Načítám skutečný stav…" : "Načtený skutečný stav");
        var activeMetric = BuildDashboardMetric(
            "Aktivní",
            loaded == 0 && total > 0 ? "…" : active.ToString(),
            loaded < total ? "Načítám skutečný stav…" : "Potvrzené hodnoty");

        root.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric("Tweaky", total.ToString(), $"{groups} kategorií"),
            BuildDashboardMetric("Recommended", recommended.ToString(), "Doporučený baseline", "SpankySuccessBrush"),
            readBackMetric,
            activeMetric));

        if (TryGetDashboardMetricText(readBackMetric, 1, out var readBackValue) &&
            TryGetDashboardMetricText(readBackMetric, 2, out var readBackDetail) &&
            TryGetDashboardMetricText(activeMetric, 1, out var activeValue) &&
            TryGetDashboardMetricText(activeMetric, 2, out var activeDetail))
        {
            VirtualDashboardMetricRefsBySection[section] =
                new VirtualDashboardMetricRefs(readBackValue, readBackDetail, activeValue, activeDetail);
        }

        return BuildDashboardCard(root, new Thickness(14, 12, 14, 12));
    }
}

