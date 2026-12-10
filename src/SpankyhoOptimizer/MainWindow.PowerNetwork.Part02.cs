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


}
