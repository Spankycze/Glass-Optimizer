using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{

    public static async Task<int> OptimizeNetworkAsyncPhase(CancellationToken token)
    {
        // RSS value deletions and a persistent MTU commit can precede a throw or
        // a lost worker answer; whenever this method leaves, the scan cache goes.
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                int result = await WorkerClientService.RunAsync<int>("modernizer-network-optimize", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
                InvalidateAdaptiveScanCache();
                return result;
            }

            var nic = NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.OperationalStatus==OperationalStatus.Up)
                .OrderByDescending(n=>n.Speed).FirstOrDefault() ?? throw new InvalidOperationException("Aktivní síťový adaptér nebyl nalezen.");
            string name = nic.Name;
            int oldMtu = ReadActiveMtu() ?? 1500;
            BackupSimple("network.mtu", oldMtu.ToString(CultureInfo.InvariantCulture));
            BackupSimple("network.mtu.adapter", name);
            string guid = nic.Id.Trim('{','}').ToLowerInvariant();
            string classPath = FindNicClassPath(guid) ?? throw new InvalidOperationException("NIC class registry key nebyl nalezen.");
            foreach (var n in new[]{"*RssBaseProcGroup","*RssBaseProcNumber","*RSSMaxProcGroup","*RssMaxProcNumber"})
            {
                BackupReg("network."+n, RegistryHive.LocalMachine, classPath, n);
                DeleteValue(RegistryHive.LocalMachine, classPath, n);
            }
            string gw = nic.GetIPProperties().GatewayAddresses.FirstOrDefault(x=>x.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString() ?? "1.1.1.1";
            uint mtuInterfaceIndex = Ipv4InterfaceIndex(nic);
            bool committed = false;
            try
            {
                foreach (int mtu in new[]{1500,1492,1488})
                {
                    if (!await TrySetActiveMtuAsync(mtuInterfaceIndex, name, mtu, token))
                        continue;
                    bool g = await ProbeDfMtuAsync(gw, mtu, token);
                    bool i = await ProbeDfMtuAsync("1.1.1.1", mtu, token);
                    if (g && i)
                    {
                        await RunAsync("netsh.exe", $"interface ipv4 set subinterface \"{name}\" mtu={mtu} store=persistent", token);
                        committed = true;
                        InvalidateAdaptiveScanCache();
                        return mtu;
                    }
                }
            }
            finally
            {
                // Cancel/exception/no candidate: restore the original active MTU with a non-cancelled token.
                if (!committed)
                    await TrySetActiveMtuAsync(mtuInterfaceIndex, name, oldMtu, CancellationToken.None);
            }
            InvalidateAdaptiveScanCache();
            return oldMtu;
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
    }
}

