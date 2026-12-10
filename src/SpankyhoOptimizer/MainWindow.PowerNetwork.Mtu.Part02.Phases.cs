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

    private void QueueBatch1Phase(StackPanel tcp, IReadOnlyDictionary<string, string> caps, int generation, string autoTuning, Stopwatch phase)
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

                QueueBatch2Phase(tcp, caps, generation, autoTuning, phase);
        });
    }

    private void QueueBatch2Phase(StackPanel tcp, IReadOnlyDictionary<string, string> caps, int generation, string autoTuning, Stopwatch phase)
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

                QueueBatch3Phase(tcp, caps, generation, autoTuning, phase);
        });
    }

    private void QueueBatch3Phase(StackPanel tcp, IReadOnlyDictionary<string, string> caps, int generation, string autoTuning, Stopwatch phase)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
                if (_section != "network" || generation != _networkAdvancedLoadGeneration) return;
                var sw = Stopwatch.StartNew();

                string selective = CapabilityValue(caps, "Selective Suspend");
                AddNicValueAdvisor(tcp, "Selective Suspend", selective, "Disabled (desktop)",
                    "Síťový adaptér nebude uspáván během nečinnosti.",
                    selective.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? OptimizationAdvisorKind.Ok : OptimizationAdvisorKind.Recommended);

                QueueBatch4Phase(tcp, caps, generation, autoTuning, phase);
        });
    }

    private void QueueBatch4Phase(StackPanel tcp, IReadOnlyDictionary<string, string> caps, int generation, string autoTuning, Stopwatch phase)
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
}

