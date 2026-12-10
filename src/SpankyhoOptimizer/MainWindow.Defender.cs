using System;
using System.Collections.Generic;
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
    private static readonly (string Id, string Label)[] DefenderStatusModules =
    {
        ("def.rt", "Real-time ochrana"),
        ("def.cloud", "Cloud protection"),
        ("def.net", "Network Protection"),
        ("def.smartscreen", "SmartScreen"),
        ("def.firewall", "Firewall")
    };

    private StackPanel? _defenderModulesHost;
    private bool _defenderModulesQueued;
    private int _defenderModulesIndex;
    private StackPanel? _defenderActionsHost;
    private bool _defenderActionsQueued;

    private async Task BuildDefenderPageAsync(CancellationToken token)
    {
        const string defenderCatalogKey = "defender|";
        if (!_tweakCache.TryGetValue(defenderCatalogKey, out _tweaks))
            _tweakCache[defenderCatalogKey] = _tweaks = CatalogService.GetTweaks("defender");

        BuildDefenderPageTailPhase(token);
    }

    private void EnsureDefenderStaticShell(bool tamper)
    {
        if (_defenderStaticHero == null || _defenderStaticStatus == null || _defenderStaticTamper != tamper)
        {
            if (_defenderStaticHero?.Parent is Panel p1) p1.Children.Remove(_defenderStaticHero);
            if (_defenderStaticStatus?.Parent is Panel p2) p2.Children.Remove(_defenderStaticStatus);
            _defenderStaticHero = null;
            _defenderStaticStatus = null;
            _defenderStaticTamper = tamper;

            var heroActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center
            };
            heroActions.Children.Add(QuickButton("Otevřít Windows Security", () =>
            {
                ProcessRunner.Open("windowsdefender://threatsettings");
                return Task.CompletedTask;
            }));

            _defenderStaticHero = BuildModernSectionHero(
                "defender",
                "Microsoft Defender",
                "Stav ochrany z reálného read-backu Windows. Pokročilé moduly i vratné akce jsou níže.",
                "SECURITY",
                tamper ? "Tamper Protection zapnutý" : "Tamper Protection nezjištěný",
                heroActions);

            _defenderStaticStatus = BuildDefenderProtectionCard();
        }

        UpdateDefenderStaticStatus();
    }

    private Border BuildDefenderProtectionCard()
    {
        _defenderStatusRows.Clear();
        var stack = new StackPanel { Spacing = 6 };

        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = "Stav ochrany",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        _defenderStatusSummary = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_defenderStatusSummary, 1);
        header.Children.Add(_defenderStatusSummary);
        stack.Children.Add(header);

        foreach (var module in DefenderStatusModules)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = module.Label,
                FontSize = 12.5,
                Foreground = TextPrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var value = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush(),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            _defenderStatusRows[module.Id] = value;
            stack.Children.Add(row);
        }

        return BuildDashboardCard(stack, new Thickness(16, 12, 16, 12));
    }


}
