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
        var (generation, status, actions) = BuildDnsControlShellPhase(attachHost);
        BuildDnsSummaryDeferredPhase(token, generation, status, attachHost);
        BuildDnsActionsDeferredPhase(token, generation, status, attachHost, actions);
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
