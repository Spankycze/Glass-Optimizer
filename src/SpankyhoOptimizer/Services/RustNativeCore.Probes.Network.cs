using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryGetInterfaceMtu(uint interfaceIndex, ushort family, out uint mtu)
    {
        mtu = 0;
        if (!IsAvailable || interfaceIndex == 0 || family is not (2 or 23)) return false;
        try { return spanky_try_get_interface_mtus(interfaceIndex, family, out mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIpv4DfEcho(uint destinationAddress, ushort payloadBytes, uint timeoutMs, out bool success)
    {
        success = false;
        if (!IsAvailable || destinationAddress == 0 || payloadBytes is < 548 or > 1472 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            success = spanky_try_ipv4_df_echo(destinationAddress, payloadBytes, timeoutMs) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIcmpEcho(string target, uint timeoutMs, out bool success, out uint roundTripMs)
    {
        success = false;
        roundTripMs = 0;
        if (!IsAvailable || Version < NetworkEchoAbi || string.IsNullOrWhiteSpace(target) ||
            target.Length > 1023 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            int verdict = spanky_try_icmp_echo(target, timeoutMs, out uint rtt);
            if (verdict is not (1 or 2)) return false;
            success = verdict == 2;
            roundTripMs = rtt;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (SEHException) { return false; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return false; }
    }

    internal static int TryDnsUdpQuery(string address, int port, byte[] request, int timeoutMs,
        byte[] responseBuffer, out int responseLength, out double elapsedMs)
    {
        responseLength = 0;
        elapsedMs = 0;
        if (!IsAvailable || Version < DnsUdpAbi || string.IsNullOrWhiteSpace(address) ||
            address.Length > 63 || port is < 1 or > 65535 || request == null ||
            request.Length is < 12 or > 512 || timeoutMs is < 1 or > 5000 ||
            responseBuffer == null || responseBuffer.Length < 65507)
            return 0;
        try
        {
            int verdict = spanky_try_dns_udp_query(address, (ushort)port, request,
                (nuint)request.Length, (uint)timeoutMs, responseBuffer,
                (nuint)responseBuffer.Length, out nuint length, out ulong elapsedUs);
            if (verdict is not (1 or 2)) return 0;
            if (verdict == 1)
            {
                if (length > (nuint)responseBuffer.Length) return 0;
                responseLength = (int)length;
            }
            elapsedMs = elapsedUs / 1000.0;
            return verdict;
        }
        catch (EntryPointNotFoundException) { return 0; }
        catch (DllNotFoundException) { _available = false; return 0; }
        catch (BadImageFormatException) { _available = false; return 0; }
        catch (SEHException) { return 0; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return 0; }
    }

    internal static bool TrySetInterfaceMtu(uint interfaceIndex, ushort family, uint mtu)
    {
        if (!IsAvailable || interfaceIndex == 0 || (family != 2 && family != 23) ||
            mtu < 576 || mtu > 9000 || (family == 23 && mtu < 1280)) return false;
        try { return spanky_try_set_interface_mtu(interfaceIndex, family, mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static IReadOnlyList<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>? TryGetNetworkAdapterSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_network_adapter_snapshot_utf8(buffer, capacity),
                    ref _networkAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 8 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') || fields[1].Contains('\r') || fields[1].Contains('\n') ||
                        !uint.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint type) || !uint.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint status) ||
                        !ulong.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong speed) || !uint.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint mtu) ||
                        !uint.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv4Index) || !uint.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv6Index))
                        return null;
                    result.Add((fields[0], fields[1], type, status, speed, mtu, ipv4Index, ipv6Index));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static (bool? FullDuplex, bool? RssEnabled, int? ReceiveQueues, bool? RscIpv4)? TryGetNetAdapterCim(string description, string name)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(description) || string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_net_adapter_cim_utf8(description, name,buffer, capacity),
                    ref _netAdapterCimHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string[] lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 1) return null;
                string[] fields = lines[0].TrimEnd('\r').Split('\t');
                if (fields.Length != 4 ||
                    !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fullDuplex) || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int rss) ||
                    !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int queues) || !int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int rsc) ||
                    fullDuplex is not (-1 or 0 or 1) || rss is not (-1 or 0 or 1) ||
                    rsc is not (-1 or 0 or 1) || queues < -1)
                    return null;
                return (TriState(fullDuplex), TriState(rss), queues == -1 ? null : queues, TriState(rsc));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }
}
