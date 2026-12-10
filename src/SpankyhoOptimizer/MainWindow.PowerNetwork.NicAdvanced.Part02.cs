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
    private void AddNicValueAdvisor(
        StackPanel host,
        string title,
        string current,
        string recommended,
        string reason,
        OptimizationAdvisorKind kind = OptimizationAdvisorKind.Test)
    {
        if (current.Equals("Unsupported", StringComparison.OrdinalIgnoreCase))
        {
            kind = OptimizationAdvisorKind.Info;
            recommended = "Driver nepodporuje";
        }
        host.Children.Add(BuildOptimizationAdvisorRow(title, current, recommended, reason, kind));
    }

    private static string ReadNicCapabilityForAdapter(IReadOnlyDictionary<string, string> caps, string title, string adapterName)
    {
        if (string.IsNullOrWhiteSpace(adapterName) ||
            !caps.TryGetValue("Adapter", out string? actual) ||
            !string.Equals(actual, adapterName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Aktivní síťový adaptér se změnil; stav původní karty nelze potvrdit. Obnovte stránku Síť.");
        return CapabilityValue(caps, title);
    }

    private static bool? NicCapabilityIsOn(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "DISABLED" or "OFF" or "NO" => false,
        "ENABLED" or "ON" or "YES" or "RX ENABLED" or "TX ENABLED" or "RX & TX ENABLED" => true,
        _ => null
    };

    private static async Task RunNicAbSafetySmokeAsync()
    {
        var guard = new NicAbMutationGuard();
        bool driverState = false;
        try
        {
            await guard.ApplyTrialAsync(() =>
            {
                driverState = true;
                throw new InvalidOperationException("synthetic post-write driver failure");
            });
            throw new InvalidOperationException("Synthetic post-write failure was ignored.");
        }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic post-write driver failure") { }
        if (!guard.MayHaveChanged || !driverState)
            throw new InvalidOperationException("NIC A/B missed partially applied driver mutation.");

        bool simulatedRollbackFailed = false;
        try
        {
            await guard.RestoreAsync(() =>
            {
                simulatedRollbackFailed = true;
                throw new InvalidOperationException("synthetic rollback failure");
            });
        }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic rollback failure") { }
        if (!simulatedRollbackFailed || !guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B lost pending rollback after restore failure.");
        await guard.RestoreAsync(() => { driverState = false; return Task.CompletedTask; });
        guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true);
        if (guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B retained a confirmed completed rollback.");

        await guard.ApplyTrialAsync(() => { driverState = true; return Task.CompletedTask; });
        bool mismatchRejected = false;
        try { guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true); }
        catch (InvalidOperationException) { mismatchRejected = true; }
        if (!mismatchRejected || !guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B accepted incorrect driver read-back.");

        await guard.RestoreAsync(() => { driverState = false; return Task.CompletedTask; });
        guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true);
        LogService.Info("network",
            "NIC_AB_SAFETY_SMOKE_OK partialWriteRollback=true rollbackRetry=true readbackRequired=true nicWrites=0");
    }

    private async Task LoadNetworkLiveStatusAsync(StackPanel live, CancellationToken token)
    {
        int generation = _navigationGeneration;
        try
        {
            var nicTask = SystemInsightService.GetActiveNetworkAsync(token);
            var capsTask = PerformanceProfilesService.GetNicCapabilitiesAsync(token);
            // Sdílí stejný 4-sample cache key jako hlavní network telemetry,
            // takže jedna návštěva stránky nespouští dvě oddělené ICMP série.
            var latencyTask = NetworkDiagnosticsService.MeasureAsync(samples: 4, token: token);
            await Task.WhenAll(nicTask, latencyTask);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "network" ||
                !ReferenceEquals(_networkLiveBody, live)) return;
            var nic = await nicTask;
            var latency = await latencyTask;
            IReadOnlyDictionary<string, string>? caps = null;
            try { caps = await capsTask; }
            catch (Exception capEx) { LogService.Error("network", "Live NIC capability read failed", capEx); }
            string liveRss = caps != null && caps.TryGetValue("RSS", out var rssState) ? rssState : "Unknown";
            string liveRsc = caps != null && caps.TryGetValue("RSC", out var rscState) ? rscState : "Unknown";
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "network" ||
                    !ReferenceEquals(_networkLiveBody, live)) return;
                live.Children.Clear();
                live.Children.Add(BuildPageSummaryStrip(
                    ("Link", nic == null ? "N/A" : $"{nic.SpeedMbps:0} Mb/s", nic == null ? "SpankyWarningBrush" : "SpankySuccessBrush"),
                    ("Latency", latency.Received == 0 ? "N/A" : $"{latency.AvgMs:0.0} ms", latency.Received == 0 ? "SpankyWarningBrush" : "SpankySuccessBrush"),
                    ("Jitter", latency.Received == 0 ? "N/A" : $"{latency.JitterMs:0.0} ms", latency.JitterMs > 8 ? "SpankyWarningBrush" : "SpankySuccessBrush"),
                    ("Loss", latency.Received == 0 ? "ICMP blokováno" : $"{latency.LossPercent:0.0} %", latency.LossPercent > 0 ? "SpankyWarningBrush" : "SpankySuccessBrush")));
                if (nic != null)
                    live.Children.Add(new TextBlock { Text = $"{nic.Description} • MTU {nic.Mtu} • RSS {liveRss} • RSC {liveRsc} • {nic.DriverProvider} {nic.DriverVersion}", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Network V3 live status failed", ex);
            if (!token.IsCancellationRequested)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested ||
                        generation != _navigationGeneration ||
                        _section != "network" ||
                        !ReferenceEquals(_networkLiveBody, live)) return;
                    live.Children.Clear();
                    live.Children.Add(new TextBlock
                    {
                        Text = "Aktuální stav sítě se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    live.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadNetworkLiveStatusAsync(live, _loadCts?.Token ?? _windowLifetimeCts.Token)));
                    ShowActionFeedback("Síť — live stav", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
    }

    private async Task ApplyNicPerformanceAsync()
    {
        string current = await PerformanceProfilesService.GetNicPerformanceSummaryAsync();
        if (!await ShowStyledConfirmAsync("NIC Max Performance", current + "\n\nSíťový adaptér se krátce restartuje a spojení může na několik sekund vypadnout.", "Použít profil", "Zrušit", "Realtek / Intel síťový profil")) return;
        int exitCode = await RunNicProgressPopupAsync();
        if (exitCode == 0)
        {
            InvalidateUiDataCache("network");
            RefreshNetworkLiveAfterMutation(_loadCts?.Token ?? _windowLifetimeCts.Token);
            if (_section == "network" && _networkAdvancedBody != null)
            {
                _networkAdvancedLoadGeneration++;
                _networkAdvancedLoadQueued = false;
                _networkAdvancedBody.Children.Clear();
                ScheduleNetworkAdvancedControls(_networkAdvancedBody);
            }
            try
            {
                string readback = await PerformanceProfilesService.GetNicTuningReadbackAsync();
                LogService.Info("NIC Max Performance completed OK");
                ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Verified, "Profil byl aplikován a ověřen.");
                await ShowStyledInfoAsync("NIC Max Performance — ověřeno", readback);
            }
            catch (Exception ex)
            {
                LogService.Error("network", "NIC post-apply read-back failed", ex);
                ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Failed, "Profil byl aplikován, ale finální ověření selhalo.");
                await ShowStyledInfoAsync("NIC Max Performance — ověření selhalo", ex.Message);
            }
        }
        else if (exitCode == -2)
        {
            LogService.Info("network", "NIC Max Performance was cancelled from the progress popup.");
        }
        else
        {
            LogService.Error("NIC Max Performance failed | ExitCode=" + exitCode);
            ShowActionFeedback("NIC Recommended", ActionFeedbackKind.Failed, "Profil se nepodařilo aplikovat nebo ověřit.");
        }
    }

    internal async Task RunNetworkDeferredRenderSmokeAsync()
    {
        await ShowSectionAsync("network");
        // Force navigation-generation churn while low-priority DNS and tweak
        // callbacks may still be queued. Cached hosts must recover without
        // stale callbacks clearing the new generation's queue ownership.
        for (int hop = 0; hop < 3; hop++)
        {
            await ShowSectionAsync("settings");
            await ShowSectionAsync("network");
        }
        int expectedTweaks = _tweaks.Count;
        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            bool advancedReady = _networkAdvancedBody != null &&
                !(_networkAdvancedBody.Children.Count == 1 &&
                  _networkAdvancedBody.Children[0] is TextBlock loading &&
                  loading.Text.StartsWith("Načítám", StringComparison.OrdinalIgnoreCase));
            if (advancedReady &&
                (_networkDnsPanelHost?.Children.Count ?? 0) == 1 &&
                (_networkTelemetryShellHost?.Children.Count ?? 0) == 1 &&
                _networkToolsCard != null && ContentStack.Children.Contains(_networkToolsCard) &&
                _networkToolsRow?.Children.Count == 3 &&
                (UseCompactSectionChrome || _networkHeroArtHost?.Children.Count == 1) &&
                CountClassicTweakCards(_networkTweakHost) == expectedTweaks &&
                !_networkDnsPanelQueued && !_networkTweakQueued &&
                !_networkTelemetryShellQueued && !_networkToolsQueued && !_networkHeroArtQueued)
                break;
            await Task.Delay(50);
        }
        if (_networkAdvancedBody == null ||
            (_networkAdvancedBody.Children.Count == 1 &&
             _networkAdvancedBody.Children[0] is TextBlock pending &&
             pending.Text.StartsWith("Načítám", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Network deferred Advanced NIC controls did not complete.");
        if ((_networkDnsPanelHost?.Children.Count ?? 0) != 1 ||
            (_networkTelemetryShellHost?.Children.Count ?? 0) != 1 ||
            _networkToolsCard == null || !ContentStack.Children.Contains(_networkToolsCard) ||
            _networkToolsRow?.Children.Count != 3 ||
            (!UseCompactSectionChrome && _networkHeroArtHost?.Children.Count != 1) ||
            CountClassicTweakCards(_networkTweakHost) != expectedTweaks ||
            _networkDnsPanelQueued || _networkTweakQueued ||
            _networkTelemetryShellQueued || _networkToolsQueued || _networkHeroArtQueued)
            throw new InvalidOperationException(
                $"Network generation handoff incomplete: dns={_networkDnsPanelHost?.Children.Count ?? -1} telemetry={_networkTelemetryShellHost?.Children.Count ?? -1} tools={_networkToolsCard != null && ContentStack.Children.Contains(_networkToolsCard)} toolButtons={_networkToolsRow?.Children.Count ?? -1} hero={_networkHeroArtHost?.Children.Count ?? -1} tweaks={CountClassicTweakCards(_networkTweakHost)}/{expectedTweaks} queued={_networkDnsPanelQueued}/{_networkTweakQueued}/{_networkTelemetryShellQueued}/{_networkToolsQueued}/{_networkHeroArtQueued}.");
        LogService.Info("NETWORK_DEFERRED_SMOKE_OK hops=3 dns=1 telemetry=1 tools=1 queued=false");
    }
}
