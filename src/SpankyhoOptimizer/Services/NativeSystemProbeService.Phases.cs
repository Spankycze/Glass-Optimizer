using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class NativeSystemProbeService
{

    private static NativeNetworkProbe? ReadNetworkCorePhase(int generation, (string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast) adapter, string dns)
    {
        string gateway = adapter.Gateway ?? string.Empty;
        bool ipv6 = adapter.Ipv6UnicastCount > 0;
        double latency = PingGateway(gateway);

        string provider = string.Empty, version = string.Empty, duplex = string.Empty, advanced = string.Empty;
        bool rss = false, rsc = false; int queues = 0;
        // These optional properties are not in the current NativeCore ABI;
        // retain their existing read-only CIM enrichment rather than silently
        // returning false/empty values after moving adapter selection native.
        ReadNetAdapterCim(adapter.Description, adapter.Name, ref duplex, ref advanced, ref rss, ref queues, ref rsc);
        var result = new NativeNetworkProbe(adapter.Name, adapter.Description, adapter.Speed / 1_000_000d,
            adapter.Mtu <= int.MaxValue ? (int)adapter.Mtu : 0, dns, ipv6, gateway, latency, rss, queues, rsc,
            duplex, provider, version, advanced);
        if (generation == Volatile.Read(ref _networkProbeGeneration))
        {
            lock (ProbeCacheLock)
            {
                if (generation == Volatile.Read(ref _networkProbeGeneration))
                {
                    _networkProbeCache = result;
                    _networkProbeAt = DateTime.UtcNow;
                }
            }
        }
        return result;
    }
}
