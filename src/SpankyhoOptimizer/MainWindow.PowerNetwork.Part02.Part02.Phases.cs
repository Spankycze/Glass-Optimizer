using System;
using System.Diagnostics;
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

    private (int Generation, TextBlock Status, StackPanel Actions) BuildDnsControlShellPhase(StackPanel attachHost)
    {
        int generation = _navigationGeneration;
        var stage = System.Diagnostics.Stopwatch.StartNew();
        // Fixed 310px chart columns squeezed DNS actions on compact windows.
        // Stack results below the controls when there is insufficient width.
        bool compactDns = (RootGrid?.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth) < 1220;
        var grid = new Grid
        {
            Tag = compactDns ? "dns-compact-layout" : "dns-wide-layout",
            ColumnSpacing = compactDns ? 0 : 16,
            RowSpacing = compactDns ? 7 : 0
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = compactDns ? new GridLength(0) : new GridLength(310)
        });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var body = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = $"Načítám DNS… • {DnsBenchmarkCatalog.Servers.Length} resolverů v katalogu",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        _networkDnsStatus = status;
        body.Children.Add(status);
        long shellStartMs = stage.ElapsedMilliseconds;

        var actions = new StackPanel { Orientation = Orientation.Vertical, Spacing = 6, Tag = "dns-actions" };
        body.Children.Add(actions);
        body.Children.Add(new TextBlock
        {
            Text = "TOP výsledky se po testu zobrazí v grafu. Apply používá pouze skutečný aktivní Ethernet/Wi‑Fi adaptér a změnu následně ověří.",
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        grid.Children.Add(body);

        _networkDnsChartHost = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        if (compactDns) Grid.SetRow(_networkDnsChartHost, 1);
        else Grid.SetColumn(_networkDnsChartHost, 1);
        grid.Children.Add(_networkDnsChartHost);

        attachHost.Children.Add(BuildSectionSurface("network", "DNS Benchmark", "Rychlost • stabilita • Primary / Secondary • rollback", grid));
        long surfaceMs = stage.ElapsedMilliseconds - shellStartMs;
        return (generation, status, actions);
    }

    private void BuildDnsSummaryDeferredPhase(CancellationToken token, int generation, TextBlock status, StackPanel attachHost)
    {
        SafeTaskService.Forget(Task.Run(() =>
        {
            string summary = DnsProfileService.GetActiveDnsSummary();
            bool rollback = DnsProfileService.HasRollbackSnapshot;
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "network" || !ReferenceEquals(_networkDnsStatus, status) || attachHost.Parent == null)
                    return;
                status.Text = summary + $" • {DnsBenchmarkCatalog.Servers.Length} resolverů v katalogu" +
                              (rollback ? " • rollback připraven" : string.Empty);
            });
        }, token), "network", "Deferred DNS summary");
    }

    private void BuildDnsActionsDeferredPhase(CancellationToken token, int generation, TextBlock status, StackPanel attachHost, StackPanel actions)
    {
        var actionsHost = actions;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "network" ||
                !ReferenceEquals(_networkDnsStatus, status) || attachHost.Parent == null || actionsHost.Children.Count > 0)
                return;

            var actionsSw = System.Diagnostics.Stopwatch.StartNew();
            var primaryActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            primaryActions.Children.Add(PrimaryQuickButton("Spustit benchmark", () => RunDnsBenchmarkPopupAsync(_networkDnsActionToken)));
            primaryActions.Children.Add(QuickButton("Aktualizovat katalog", () => UpdateDnsCatalogAsync(status, _networkDnsActionToken)));
            actionsHost.Children.Add(primaryActions);
            if (DnsProfileService.HasRollbackSnapshot)
            {
                actionsHost.Children.Add(QuickButton("Vrátit původní DNS", async () =>
                {
                    string result = await DnsProfileService.RollbackAsync(_networkDnsActionToken);
                    RefreshNetworkDnsDashboardStatus();
                    ShowActionFeedback("DNS", ActionFeedbackKind.Verified, result);
                }));
            }
            LogService.Info("performance", $"NETWORK_DNS_ACTIONS_DEFERRED ms={actionsSw.ElapsedMilliseconds}");
        });
    }
}

