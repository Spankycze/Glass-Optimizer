using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{

    private static IReadOnlyDictionary<string, string> ReadCapabilitiesPhase(CancellationToken token, System.Diagnostics.Stopwatch total, string name, long adapterMs, int generation, List<NicProperty> properties, RssReadResult rss, RscReadResult rsc, SelectiveSuspendReadResult selective, long propertiesMs, long linkMs)
    {
        Parallel.Invoke(
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token },
            () => { var sw = System.Diagnostics.Stopwatch.StartNew(); properties = ReadAdvancedProperties(name); propertiesMs = sw.ElapsedMilliseconds; },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                rss = ReadRssState(name);
                rsc = ReadRscState(name);
                selective = ReadSelectiveSuspend(name);
                linkMs = sw.ElapsedMilliseconds;
            });

        token.ThrowIfCancellationRequested();
        LogService.Info("performance",
            $"NIC_CAPABILITY_PHASE adapterMs={adapterMs} propertiesMs={propertiesMs} linkMs={linkMs} totalMs={total.ElapsedMilliseconds}");

        var rxBuffers = FindProperty(properties, ReceiveBufferNames);
        var txBuffers = FindProperty(properties, TransmitBufferNames);
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Adapter"] = name,
            ["Interrupt Moderation"] = FindProperty(properties, InterruptModerationNames)?.DisplayValue ?? "Unsupported",
            ["Flow Control"] = FindProperty(properties, FlowControlNames)?.DisplayValue ?? "Unsupported",
            ["Packet Coalescing"] = FindProperty(properties, PacketCoalescingNames)?.DisplayValue ?? "Unsupported",
            ["Energy Efficient Ethernet"] = FindProperty(properties, EeeNames)?.DisplayValue ?? "Unsupported",
            ["Green Ethernet"] = FindProperty(properties, GreenEthernetNames)?.DisplayValue ?? "Unsupported",
            ["Power Saving Mode"] = FindProperty(properties, PowerSavingNames)?.DisplayValue ?? "Unsupported",
            ["LSO IPv4"] = FindProperty(properties, LsoIpv4Names)?.DisplayValue ?? "Unsupported",
            ["LSO IPv6"] = FindProperty(properties, LsoIpv6Names)?.DisplayValue ?? "Unsupported",
            ["Receive Buffers"] = rxBuffers?.DisplayValue ?? "Unsupported",
            ["Receive Buffers Options"] = rxBuffers == null ? string.Empty : string.Join("\u001F", rxBuffers.ValidDisplayValues),
            ["Transmit Buffers"] = txBuffers?.DisplayValue ?? "Unsupported",
            ["Transmit Buffers Options"] = txBuffers == null ? string.Empty : string.Join("\u001F", txBuffers.ValidDisplayValues),
            ["RSS"] = FormatRssState(rss),
            ["RSC"] = FormatRscState(rsc),
            ["Selective Suspend"] = FormatSelectiveSuspendState(selective)
        };

        lock (CapabilityCacheLock)
        {
            if (generation != _capabilityCacheGeneration)
                throw new InvalidOperationException("Stav síťové karty se během načítání změnil; opakujte načtení.");
            _capabilityCache = snapshot;
            _capabilityCacheAdapter = name;
            _capabilityCacheAt = DateTime.UtcNow;
        }
        return snapshot;
    }
}
