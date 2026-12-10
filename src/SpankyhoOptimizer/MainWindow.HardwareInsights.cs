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
    private UIElement? _memoryRecommendedPanel;
    private DateTime _memoryRecommendedAt;

    private void InvalidateMemoryRecommendedPanel()
    {
        _memoryRecommendedPanel = null;
        _memoryRecommendedAt = default;
    }

    private Task BuildNetworkTelemetryAsync(CancellationToken token)
    {
        _networkTelemetryShellHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(_networkTelemetryShellHost);
        ScheduleNetworkTelemetryShell(token);
        return Task.CompletedTask;
    }

    private void ScheduleNetworkTelemetryShell(CancellationToken token)
    {
        StackPanel? host = _networkTelemetryShellHost;
        int generation = _navigationGeneration;
        if (host == null || host.Children.Count > 0 ||
            (_networkTelemetryShellQueued && _networkTelemetryShellQueuedGeneration == generation)) return;
        _networkTelemetryShellQueued = true;
        _networkTelemetryShellQueuedGeneration = generation;
        bool accepted = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Never release a newer navigation's queue ticket or populate a
            // replacement host from this stale callback.
            if (generation != _navigationGeneration ||
                _networkTelemetryShellQueuedGeneration != generation ||
                !ReferenceEquals(_networkTelemetryShellHost, host)) return;
            _networkTelemetryShellQueued = false;
            _networkTelemetryShellQueuedGeneration = -1;
            if (token.IsCancellationRequested || _section != "network" ||
                host.Children.Count > 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var body = new StackPanel { Spacing = 8 };
            _networkTelemetryBody = body;
            body.Children.Add(new TextBlock { Text = "Načítám stav adaptéru…", Foreground = TextSecondaryBrush() });
            host.Children.Add(BuildSectionSurface("network", "Připojení", "Aktivní adaptér • rychlost • ping • MTU • RSS", body));
            var kickoff = System.Diagnostics.Stopwatch.StartNew();
            var telemetryTask = LoadNetworkTelemetryAsync(body, token);
            if (kickoff.ElapsedMilliseconds >= 8)
                LogService.Info("performance", $"NETWORK_TELEMETRY_KICKOFF ms={kickoff.ElapsedMilliseconds}");
            SafeTaskService.Forget(telemetryTask, "network", "Lazy network telemetry");
        });
        if (!accepted && _networkTelemetryShellQueuedGeneration == generation &&
            ReferenceEquals(_networkTelemetryShellHost, host))
        {
            _networkTelemetryShellQueued = false;
            _networkTelemetryShellQueuedGeneration = -1;
        }
    }

    private async Task LoadNetworkTelemetryAsync(StackPanel body, CancellationToken token)
    {
        int generation = _navigationGeneration;
        await LoadNetworkTelemetryAsyncPhase(body, token, generation);
    }


}