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
    private async Task ApplyMtuPresetAsync(int mtu, bool applyIpv6, TextBlock status, bool skipConfirm = false)
    {
        if (mtu < 576 || mtu > 9000)
        {
            await ShowMessageAsync("MTU Optimizer", "Povolený rozsah je 576–9000. IPv6 vyžaduje minimálně 1280.");
            return;
        }
        if (applyIpv6 && mtu < 1280)
        {
            await ShowMessageAsync("MTU Optimizer", "IPv6 MTU nesmí být nižší než 1280.");
            return;
        }

        if (!skipConfirm && !await ShowStyledConfirmAsync(
            "Změnit MTU?",
            $"Nastavit IPv4 MTU na {mtu}" + (applyIpv6 ? " a stejnou hodnotu také pro IPv6." : "."),
            "Použít", "Zrušit", "Aktivní fyzický adaptér • trvalá změna • ověření")) return;

        try
        {
            status.Text = $"Aplikuji MTU {mtu}…";
            var after = await MtuOptimizerService.ApplyAsync(mtu, applyIpv6, _loadCts?.Token ?? _windowLifetimeCts.Token);
            string ipv6Mtu = after.Ipv6Mtu > 0 ? after.Ipv6Mtu.ToString() : "N/A";
            string detail = after.Ipv4Mtu == mtu
                ? $"Ověřeno: {after.Name} • IPv4 MTU {after.Ipv4Mtu} • IPv6 MTU {ipv6Mtu}"
                : $"Ověřeno: {after.Name} • požadováno IPv4 MTU {mtu} → Windows/driver přijal {after.Ipv4Mtu} • IPv6 MTU {ipv6Mtu}";
            status.Text = detail;
            InvalidateUiDataCache("network-live");
            RefreshNetworkLiveAfterMutation(_loadCts?.Token ?? _windowLifetimeCts.Token);
            ShowActionFeedback("MTU", ActionFeedbackKind.Verified, detail);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("network", "MTU apply failed", ex);
            string rollbackDetail = "Změnu MTU se nepodařilo dokončit. " + ex.Message;
            status.Text = rollbackDetail;
            ShowActionFeedback("MTU", ActionFeedbackKind.Failed, rollbackDetail);
            await ShowMessageAsync("MTU Optimizer", rollbackDetail);
            await RefreshMtuStatusAsync(status);
        }
    }

    internal async Task RunMtuReadbackSmokeAsync()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string result = await MtuOptimizerService.RunReadbackSmokeAsync();
        sw.Stop();
        LogService.Info($"MTU_READBACK_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} detail={result}");
    }

    internal async Task RunMtuProbeSmokeAsync()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await MtuOptimizerService.DetectRecommendedAsync();
        sw.Stop();
        if (result.CurrentMtu <= 0 || result.RecommendedMtu < 576 || result.RecommendedMtu > 1500)
            throw new InvalidOperationException($"MTU probe vrátil neplatná data: current={result.CurrentMtu} recommended={result.RecommendedMtu}.");
        LogService.Info("network", $"MTU_PROBE_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} adapter={result.Adapter.Name} current={result.CurrentMtu} recommended={result.RecommendedMtu} target={result.Target} conclusive={result.Conclusive}");
    }

    private void ScheduleNetworkAdvancedControls(StackPanel tcp)
    {
        if (tcp.Children.Count >= 3) return;
        if (_networkAdvancedLoadQueued)
            return;

        int generation = _networkAdvancedLoadGeneration;
        _networkAdvancedLoadQueued = true;
        tcp.Children.Clear();
        tcp.Children.Add(new TextBlock { Text = "Načítám capability aktivního NIC driveru…", Foreground = TextSecondaryBrush() });

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_section != "network" || generation != _networkAdvancedLoadGeneration)
            {
                if (generation == _networkAdvancedLoadGeneration)
                    _networkAdvancedLoadQueued = false;
                return;
            }

            SafeTaskService.Forget(
                LoadNetworkAdvancedControlsTrackedAsync(tcp, _loadCts?.Token ?? _windowLifetimeCts.Token, generation),
                "network",
                "NIC capability controls");
        })) _networkAdvancedLoadQueued = false;
    }

    private async Task LoadNetworkAdvancedControlsTrackedAsync(StackPanel tcp, CancellationToken token, int generation)
    {
        try
        {
            await LoadNetworkAdvancedControlsAsync(tcp, token, generation);
        }
        finally
        {
            if (generation == _networkAdvancedLoadGeneration)
                _networkAdvancedLoadQueued = false;
        }
    }

    private async Task LoadNetworkAdvancedControlsAsync(StackPanel tcp, CancellationToken token, int generation)
    {
        var phase = Stopwatch.StartNew();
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

    private void QueueNetworkAdvancedCapabilityUiBatches(
        StackPanel tcp,
        IReadOnlyDictionary<string, string> caps,
        string autoTuning,
        Stopwatch phase)
    {
        int generation = _networkAdvancedLoadGeneration;
        tcp.Children.Clear();

        void QueueBatch1()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_section != "network" || generation != _networkAdvancedLoadGeneration) return;
                var sw = Stopwatch.StartNew();

                AddNicAdvancedCapabilityCard(tcp, caps, "Energy Efficient Ethernet",
                    "Úsporné uspávání linky může přidat wake latency na desktopu.",
                    new[] { "Energy-Efficient Ethernet", "Energy Efficient Ethernet", "EEE", "Advanced EEE" },
                    recommendedOn: false);
                AddNicAdvancedCapabilityCard(tcp, caps, "Green Ethernet",
                    "Driverové šetření linky není potřeba pro desktopový low-latency profil.",
                    new[] { "Green Ethernet", "Green Ethernet Lite", "EnableGreenEthernet" },
                    recommendedOn: false);
                AddNicAdvancedCapabilityCard(tcp, caps, "Power Saving Mode",
                    "NIC power saving může přepínat adaptér do úsporných stavů při nečinnosti.",
                    new[] { "Power Saving Mode", "System Idle Power Saver", "Ultra Low Power Mode", "PowerSavingMode" },
                    recommendedOn: false);
                AddNicAdvancedCapabilityCard(tcp, caps, "Interrupt Moderation",
                    "Nižší batching může pomoci latenci, ale zvýšit CPU load; výsledek závisí na driveru a síti.",
                    new[] { "Interrupt Moderation", "InterruptModeration" },
                    allowAbTest: true);

                QueueBatch2();
            });
        }

        void QueueBatch2()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_section != "network" || generation != _networkAdvancedLoadGeneration) return;
                var sw = Stopwatch.StartNew();

                AddNicAdvancedCapabilityCard(tcp, caps, "Flow Control",
                    "Při zahlcení může být výhodné ON i OFF; Optimizer proto rozhodne jen měřením.",
                    new[] { "Flow Control", "FlowControl" },
                    allowAbTest: true);
                AddNicAdvancedCapabilityCard(tcp, caps, "Packet Coalescing",
                    "Coalescing snižuje počet interruptů, ale může měnit latency/CPU trade-off.",
                    new[] { "Packet Coalescing", "DMA Coalescing", "PacketCoalescing", "DMACoalescing" },
                    allowAbTest: true);
                AddNicAdvancedCapabilityCard(tcp, caps, "LSO IPv4",
                    "Large Send Offload může zlepšit throughput nebo naopak latency podle NIC/driveru.",
                    new[] { "Large Send Offload v2 (IPv4)", "Large Send Offload V2 (IPv4)", "*LsoV2IPv4" },
                    allowAbTest: true);
                AddNicAdvancedCapabilityCard(tcp, caps, "LSO IPv6",
                    "IPv6 LSO se netuní naslepo; změna se má nechat pouze pokud A/B měření vyjde lépe.",
                    new[] { "Large Send Offload v2 (IPv6)", "Large Send Offload V2 (IPv6)", "*LsoV2IPv6" },
                    allowAbTest: true);

                QueueBatch3();
            });
        }

        void QueueBatch3()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_section != "network" || generation != _networkAdvancedLoadGeneration) return;
                var sw = Stopwatch.StartNew();

                string selective = CapabilityValue(caps, "Selective Suspend");
                AddNicValueAdvisor(tcp, "Selective Suspend", selective, "Disabled (desktop)",
                    "Síťový adaptér nebude uspáván během nečinnosti.",
                    selective.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? OptimizationAdvisorKind.Ok : OptimizationAdvisorKind.Recommended);

                QueueBatch4();
            });
        }

        void QueueBatch4()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_section != "network" || generation != _networkAdvancedLoadGeneration) return;
                var sw = Stopwatch.StartNew();

                AddNicValueAdvisor(tcp, "TCP Auto-Tuning", autoTuning, "Normal",
                    "Windows receive-window autotuning má zůstat v Normal; Disabled může omezit throughput.",
                    autoTuning.Equals("normal", StringComparison.OrdinalIgnoreCase) ? OptimizationAdvisorKind.Ok : OptimizationAdvisorKind.Recommended);

                string selective = CapabilityValue(caps, "Selective Suspend");
                LogService.Info("performance",
                    $"NETWORK_ADVANCED_CAPABILITY totalMs={phase.ElapsedMilliseconds} uiBatched=true interrupt={CapabilityValue(caps, "Interrupt Moderation")} flow={CapabilityValue(caps, "Flow Control")} packet={CapabilityValue(caps, "Packet Coalescing")} selective={selective} autotuning={autoTuning}");
            });
        }

        QueueBatch1();
    }

    private static string CapabilityValue(IReadOnlyDictionary<string, string> caps, string key) =>
        caps.TryGetValue(key, out var value) ? value : "Unsupported";
}
