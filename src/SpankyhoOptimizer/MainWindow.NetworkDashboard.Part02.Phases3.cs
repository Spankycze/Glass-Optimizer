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

    private async Task HydrateNetworkHeroAsyncPhase(CancellationToken token, int generation, TextBlock? heroState)
    {
        try
        {
            // These services may deserialize a persisted cache or perform
            // native probe setup synchronously before returning a Task. Keep
            // those initial synchronous costs off the WinUI dispatcher.
            var (nic, latency) = await Task.Run(async () =>
            {
                var nicTask = SystemInsightService.GetActiveNetworkAsync(token);
                // Share the existing four-sample ICMP measurement cache with live panels.
                var latencyTask = NetworkDiagnosticsService.MeasureAsync(samples: 4, token: token);
                await Task.WhenAll(nicTask, latencyTask).ConfigureAwait(false);
                return (await nicTask.ConfigureAwait(false),
                    await latencyTask.ConfigureAwait(false));
            }, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "network" || heroState == null || !ReferenceEquals(_networkHeroState, heroState)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "network" || heroState == null || !ReferenceEquals(_networkHeroState, heroState)) return;
                string nextText = nic == null
                    ? "Aktivní adaptér nenalezen."
                    : $"{nic.Description} • {nic.SpeedMbps:0} Mb/s • MTU {nic.Mtu}" +
                      (latency.Received > 0 ? $" • {latency.AvgMs:0.0} ms" : string.Empty);
                if (!string.Equals(heroState.Text, nextText, StringComparison.Ordinal))
                    heroState.Text = nextText;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogService.Error("network", "Network hero hydration failed", ex);
        }
    }
}
