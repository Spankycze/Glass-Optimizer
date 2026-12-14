using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsProfileService
{
    internal static Task<string> RunReadbackGuardSmokeAsync()
    {
        var (expected, clean, leaked) = DnsReadbackGuardPhaseA();
        DnsReadbackGuardPhaseB(expected, clean, leaked);
        DnsReadbackGuardPhaseC(clean);
        return DnsReadbackGuardPhaseDAsync();
    }

    private static bool IsDnsTargetAdapter(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) return false;

        string identity = (nic.Name + " " + nic.Description).ToLowerInvariant();
        if (BlockedAdapterKeywords.Any(identity.Contains)) return false;

        try
        {
            var props = nic.GetIPProperties();
            bool hasIpv4 = props.UnicastAddresses.Any(x =>
                x.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(x.Address));
            bool hasDefaultGateway = props.GatewayAddresses.Any(x =>
                x.Address.AddressFamily == AddressFamily.InterNetwork &&
                !x.Address.Equals(IPAddress.Any) && !x.Address.Equals(IPAddress.None));
            return hasIpv4 && hasDefaultGateway;
        }
        catch { return false; }
    }

    private static IEnumerable<NetworkInterface> ActiveAdapters() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(IsDnsTargetAdapter)
        .OrderByDescending(x => x.Speed);


}
