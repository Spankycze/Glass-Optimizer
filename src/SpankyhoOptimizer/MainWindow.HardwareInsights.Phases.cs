using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadNetworkTelemetryAsyncPhase(StackPanel body, CancellationToken token, int generation)
    {
        try
        {
            // All three nominally async services can perform synchronous cache
            // reads / native initialization before their first await. Those
            // cold costs belong on a worker, not the WinUI dispatcher.
            var (nic, latency, caps) = await Task.Run(async () =>
            {
                var nicTask = SystemInsightService.GetActiveNetworkAsync(token);
                var capsTask = PerformanceProfilesService.GetNicCapabilitiesAsync(token);
                var latencyTask = NetworkDiagnosticsService.MeasureAsync(samples: 4, token: token);
                await Task.WhenAll(nicTask, latencyTask).ConfigureAwait(false);
                var nic = await nicTask.ConfigureAwait(false);
                var latency = await latencyTask.ConfigureAwait(false);
                IReadOnlyDictionary<string, string>? caps = null;
                try { caps = await capsTask.ConfigureAwait(false); }
                catch (Exception capEx) { LogService.Error("network", "Telemetry NIC capability read failed", capEx); }
                return (nic, latency, caps);
            }, token).ConfigureAwait(false);
            string rssState = caps != null && caps.TryGetValue("RSS", out var rssValue) ? rssValue : "Neznámé";
            string rscState = caps != null && caps.TryGetValue("RSC", out var rscValue) ? rscValue : "Neznámé";
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "network" ||
                !ReferenceEquals(_networkTelemetryBody, body)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "network" ||
                    !ReferenceEquals(_networkTelemetryBody, body)) return;
                body.Children.Clear();
                if (nic == null) body.Children.Add(new TextBlock { Text = "Aktivní síťový adaptér nebyl nalezen.", Foreground = TextSecondaryBrush() });
                else
                {
                    bool rssEnabled = rssState.Equals("Enabled", StringComparison.OrdinalIgnoreCase);
                    bool rscEnabled = rscState.Equals("Enabled", StringComparison.OrdinalIgnoreCase);
                    string rssDisplay = rssEnabled ? "Zapnuto" : rssState.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? "Vypnuto" : rssState;
                    string rscDisplay = rscEnabled ? "Zapnuto" : rscState.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? "Vypnuto" : rscState;
                    string rssDetail = rssEnabled && nic.RssQueues > 0
                        ? $"{nic.RssQueues} front"
                        : rssDisplay;

                    // Reflow network status metrics at the actual content width.
                    // Four hardwired columns truncated labels in compact windows.
                    var speedTile = BuildNetworkMetricTile("Rychlost", $"{nic.SpeedMbps:0} Mb/s", nic.Description, "SpankySuccessBrush");
                    var pingTile = BuildNetworkMetricTile("Ping", latency.Received == 0 ? "N/A" : $"{latency.AvgMs:0.0} ms",
                        latency.Received == 0 ? "Bez ICMP odpovědi" : $"jitter {latency.JitterMs:0.0} ms • loss {latency.LossPercent:0.0} %");
                    var mtuTile = BuildNetworkMetricTile("MTU", nic.Mtu.ToString(), "DNS zůstává oddělené");
                    var rssTile = BuildNetworkMetricTile("RSS", rssDisplay, rssDetail,
                        rssEnabled ? "SpankySuccessBrush" : "SpankyWarningBrush");
                    body.Children.Add(BuildDashboardMetricGrid(
                        speedTile, pingTile, mtuTile, rssTile));

                    var detailRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(0, 3, 0, 0) };
                    detailRow.Children.Add(Badge($"RSC {rscDisplay}", rscEnabled ? "SpankySuccessBrush" : "SpankyInfoBrush"));
                    detailRow.Children.Add(Badge($"{nic.DriverProvider} {nic.DriverVersion}".Trim(), "SpankyInfoBrush"));
                    body.Children.Add(detailRow);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Lazy network telemetry failed", ex);
            if (!token.IsCancellationRequested) DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "network" ||
                    !ReferenceEquals(_networkTelemetryBody, body)) return;
                body.Children.Clear();
                body.Children.Add(new TextBlock
                {
                    Text = "Aktuální stav sítě se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                body.Children.Add(QuickButton("Načíst znovu", () =>
                    LoadNetworkTelemetryAsync(body, _loadCts?.Token ?? _windowLifetimeCts.Token)));
                ShowActionFeedback("Síť — připojení", ActionFeedbackKind.Failed, ex.Message);
            });
        }
    }
}
