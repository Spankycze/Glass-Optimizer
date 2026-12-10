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

    private async Task LoadNetworkAdvancedControlsAsyncPhase(StackPanel tcp, CancellationToken token, int generation, System.Diagnostics.Stopwatch phase)
    {
        try
        {
            // The nominally async capability service performs a synchronous
            // NIC route/adapter identity lookup and persisted-cache file read
            // before its first await. Keep those cold operations off the
            // WinUI dispatcher; their shared cache is already lock-protected.
            var capsTask = Task.Run(
                () => PerformanceProfilesService.GetNicCapabilitiesAsync(token), token);
            // This is read-only UI presentation, not an optimization decision.
            // Reuse the verified TCP snapshot and refresh stale values off-thread
            // rather than starting netsh.exe on every Network navigation after
            // its 45-second live TTL. Mutations explicitly invalidate the cache.
            // A first UI snapshot may synchronously read the persistent
            // netsh result from disk, so keep this pre-await work off UI too.
            var autoTuningTask = Task.Run(
                () => TcpGlobalStateService.GetValueForUiAsync("autotuninglevel", token), token);
            await Task.WhenAll(capsTask, autoTuningTask);
            var caps = await capsTask;
            string autoTuning = await autoTuningTask ?? "Unknown";
            if (token.IsCancellationRequested || generation != _networkAdvancedLoadGeneration || _section != "network" || !ReferenceEquals(_networkAdvancedBody, tcp)) return;
            QueueNetworkAdvancedCapabilityUiBatches(tcp, caps, autoTuning, phase);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "NIC capability controls failed", ex);
            if (_section == "network" && generation == _networkAdvancedLoadGeneration)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_section != "network" || generation != _networkAdvancedLoadGeneration || !ReferenceEquals(_networkAdvancedBody, tcp)) return;
                    tcp.Children.Clear();
                    tcp.Children.Add(new TextBlock
                    {
                        Text = "NIC capability se nepodařilo načíst: " + ex.Message,
                        Foreground = UiBrush("SpankyWarningBrush"),
                        TextWrapping = TextWrapping.Wrap
                    });
                    tcp.Children.Add(QuickButton("Načíst znovu", () =>
                    {
                        _networkAdvancedLoadGeneration++;
                        _networkAdvancedLoadQueued = false;
                        tcp.Children.Clear();
                        ScheduleNetworkAdvancedControls(tcp);
                        return Task.CompletedTask;
                    }));
                    ShowActionFeedback("Síťová karta", ActionFeedbackKind.Failed, ex.Message);
                });
        }
    }
}
