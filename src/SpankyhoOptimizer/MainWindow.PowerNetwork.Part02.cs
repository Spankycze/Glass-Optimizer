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
    internal async Task RunPowerUiSmokeAsync()
    {
        LogService.Info("POWER_UI_SMOKE begin");
        _section = "power";
        await ShowSectionAsync("power");
        await Task.Delay(750);
        LogService.Info("POWER_UI_SMOKE_LAYOUT_SETTLED");
        int exitCode = await RunPowerProfileProgressPopupAsync(true);
        if (exitCode != 0) throw new InvalidOperationException("Power progress popup smoke failed: " + exitCode);
        InvalidatePowerPageCache();
        PowerPlanStateService.InvalidateCache();
        await Task.Delay(120);
        await ShowSectionAsync("power");
        await Task.Delay(150);
        LogService.Info("POWER_UI_SMOKE_OK");
    }

    private void BuildNetworkPerformancePanel(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var networkUiPerf = System.Diagnostics.Stopwatch.StartNew();
        var heroHost = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Insert(0, heroHost);
        long shellMs = networkUiPerf.ElapsedMilliseconds;

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "network" ||
                !ContentStack.Children.Contains(heroHost) || heroHost.Children.Count > 0) return;
            var deferred = System.Diagnostics.Stopwatch.StartNew();
            heroHost.Children.Add(BuildNetworkDashboardHero(token));
            LogService.Info("performance", $"NETWORK_HERO_DEFERRED ms={deferred.ElapsedMilliseconds}");
        });

    }

    private void BuildNetworkDashboardBody(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var perf = System.Diagnostics.Stopwatch.StartNew();
        long phase = 0;

        var dnsHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        _networkDnsPanelHost = dnsHost;
        _networkDnsActionToken = token;
        ContentStack.Children.Add(dnsHost);
        ScheduleNetworkDnsControlPanel(token);
        long dnsMs = perf.ElapsedMilliseconds - phase; phase = perf.ElapsedMilliseconds;
        BuildMtuOptimizerPanel();
        ContentStack.Children.Add(BuildBufferbloatPanel());
        long mtuMs = perf.ElapsedMilliseconds - phase; phase = perf.ElapsedMilliseconds;

        ContentStack.Children.Add(BuildFlatSectionHeader(
            "Síťová karta",
            "Recommended profil a pokročilé capability aktivního adaptéru"));

        var nicHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(nicHost);
        ScheduleNetworkNicRecommendedPanel(nicHost, token);
        long nicMs = perf.ElapsedMilliseconds - phase; phase = perf.ElapsedMilliseconds;

        var advancedHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        advancedHost.Children.Add(BuildFlatSectionHeader(
            "Pokročilé volby síťové karty",
            "Ruční volby adaptéru • pouze podporované funkce driveru"));
        var tcp = new StackPanel { Spacing = 9 };
        _networkAdvancedBody = tcp;
        advancedHost.Children.Add(tcp);
        ContentStack.Children.Add(advancedHost);
        long advancedShellMs = perf.ElapsedMilliseconds - phase; phase = perf.ElapsedMilliseconds;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "network" &&
                ReferenceEquals(_networkAdvancedBody, tcp) && ContentStack.Children.Contains(advancedHost))
                ScheduleNetworkAdvancedControls(tcp);
        });
        long scheduleMs = perf.ElapsedMilliseconds - phase;

        LogService.Info("performance", $"NETWORK_DASHBOARD_BODY dnsMs={dnsMs} mtuMs={mtuMs} nicMs={nicMs} advancedShellMs={advancedShellMs} scheduleMs={scheduleMs} totalMs={perf.ElapsedMilliseconds}");
    }

    private void ScheduleNetworkNicRecommendedPanel(StackPanel host, CancellationToken token)
    {
        int generation = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "network" ||
                !ContentStack.Children.Contains(host) ||
                host.Children.Count > 0)
                return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var body = new StackPanel { Spacing = 9 };
            body.Children.Add(new TextBlock
            {
                Text = "Jeden bezpečný profil pro aktivní adaptér. Použije jen funkce, které driver skutečně podporuje.",
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            body.Children.Add(ActionCard(
                "Doporučené",
                "Vypne úsporné funkce adaptéru, zachová citlivé volby latence a výsledek následně ověří.",
                "Použít",
                ApplyNicPerformanceAsync));
            host.Children.Add(BuildSectionSurface("network", "Výkon síťové karty", "Doporučený profil • ověřený skutečný stav", body));
            LogService.Info("performance", $"NETWORK_NIC_RECOMMENDED_DEFERRED ms={sw.ElapsedMilliseconds}");
        });
    }

    private void ScheduleNetworkTweakCards(CancellationToken token)
    {
        StackPanel? host = _networkTweakHost;
        int generation = _navigationGeneration;
        if (host == null || host.Children.Count > 0 ||
            (_networkTweakQueued && _networkTweakQueuedGeneration == generation)) return;
        // A queued callback from an earlier navigation must not suppress the
        // new page's work or clear the new generation's queued marker.
        _networkTweakQueued = true;
        _networkTweakQueuedGeneration = generation;
        bool accepted = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration ||
                _networkTweakQueuedGeneration != generation ||
                !ReferenceEquals(_networkTweakHost, host)) return;
            _networkTweakQueued = false;
            _networkTweakQueuedGeneration = -1;
            if (token.IsCancellationRequested || _section != "network" ||
                host.Children.Count > 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildClassicTweakCards(host);
        });
        if (!accepted && _networkTweakQueuedGeneration == generation &&
            ReferenceEquals(_networkTweakHost, host))
        {
            _networkTweakQueued = false;
            _networkTweakQueuedGeneration = -1;
        }
    }

    private void ScheduleNetworkDnsControlPanel(CancellationToken token)
    {
        StackPanel? host = _networkDnsPanelHost;
        int generation = _navigationGeneration;
        if (host == null || host.Children.Count > 0 ||
            (_networkDnsPanelQueued && _networkDnsPanelQueuedGeneration == generation)) return;
        _networkDnsPanelQueued = true;
        _networkDnsPanelQueuedGeneration = generation;
        bool accepted = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // A stale callback cannot consume the latest navigation's queue
            // ownership, even when it targets the same cached host.
            if (generation != _navigationGeneration ||
                _networkDnsPanelQueuedGeneration != generation ||
                !ReferenceEquals(_networkDnsPanelHost, host)) return;
            _networkDnsPanelQueued = false;
            _networkDnsPanelQueuedGeneration = -1;
            if (token.IsCancellationRequested || _section != "network" ||
                host.Children.Count > 0) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildDnsControlPanel(token, host);
        });
        if (!accepted && _networkDnsPanelQueuedGeneration == generation &&
            ReferenceEquals(_networkDnsPanelHost, host))
        {
            _networkDnsPanelQueued = false;
            _networkDnsPanelQueuedGeneration = -1;
        }
    }

    private void BuildDnsControlPanel(CancellationToken token, StackPanel attachHost)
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

        var chartHost = _networkDnsChartHost;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "network" ||
                !ReferenceEquals(_networkDnsChartHost, chartHost) || chartHost == null || attachHost.Parent == null)
                return;
            var chartSw = System.Diagnostics.Stopwatch.StartNew();
            RenderDnsDashboardChart(chartHost, _lastDnsDashboardResults);
            LogService.Info("performance", $"NETWORK_DNS_CHART_DEFERRED ms={chartSw.ElapsedMilliseconds}");
        });
    }

    private void BuildMtuOptimizerPanel()
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(host);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "network" || !ContentStack.Children.Contains(host)) return;
            if (host.Children.Count == 0) BuildMtuOptimizerPanelCore(host, generation);
        });
    }
}
