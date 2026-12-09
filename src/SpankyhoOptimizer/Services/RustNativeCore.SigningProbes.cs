using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private static int _cimRowsHint = CimRowsCapacity;

    private static string? ReadCimRows(Func<nint, nuint, nint> invoke)
    {
        if (!TryReadUtf8Snapshot(invoke, ref _cimRowsHint, 4 * 1024 * 1024, out byte[] bytes))
            return null;
        return Encoding.UTF8.GetString(bytes);
    }

    private static IReadOnlyList<(string Name, string ComponentId)>? ParseDisabledBindings(string text)
    {
        var result = new List<(string, string)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                string.IsNullOrWhiteSpace(fields[1]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                fields[1].Contains('\r') || fields[1].Contains('\n'))
                return null;
            result.Add((fields[0], fields[1]));
        }
        return result;
    }

    private const uint ModernizerServiceStateAbi = 0x000D6200;
    private static int _modernizerServiceStateHint = 64;

    internal readonly record struct ModernizerServiceState(
        bool LltdioManual, bool ArmouryPresent, bool ArmouryDisabled,
        int VendorPresent, int VendorTuned);

    internal static ModernizerServiceState? TryGetModernizerServiceState()
    {
        if (!IsAvailable || Version < ModernizerServiceStateAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_modernizer_service_state_utf8,
                    ref _modernizerServiceStateHint, 256, out byte[] bytes))
                return null;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            if (lines.Length != 2 || lines[1].Length != 0) return null;
            string[] fields = lines[0].Split('\t');
            if (fields.Length != 5 ||
                (fields[0] != "0" && fields[0] != "1") ||
                (fields[1] != "0" && fields[1] != "1") ||
                (fields[2] != "0" && fields[2] != "1") ||
                !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorPresent) ||
                !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorTuned) ||
                vendorTuned > vendorPresent || (fields[2] == "1" && fields[1] != "1"))
                return null;
            return new ModernizerServiceState(fields[0] == "1", fields[1] == "1",
                fields[2] == "1", vendorPresent, vendorTuned);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // The adapter snapshot gained the IPv4 unicast column and started asking the
    // kernel for gateway lists, so readers must not parse an older payload.
    private const uint AdapterSnapshotGatewaysAbi = 0x000D2F00;

    internal static IReadOnlyList<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>? TryGetMtuAdapterSnapshot()
    {
        if (!IsAvailable || Version < AdapterSnapshotGatewaysAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_mtu_adapter_snapshot_utf8(buffer, capacity),
                    ref _mtuAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 12 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields.Take(2).Any(x => x.Contains('\r') || x.Contains('\n')) ||
                        !uint.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint type) || !uint.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint up) || up > 1 ||
                        !ulong.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong speed) || !uint.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint mtu) ||
                        !uint.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv4Index) || !uint.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv6Index) ||
                        !uint.TryParse(fields[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv6UnicastCount) || ipv6UnicastCount > 256) return null;
                    string? gateway = string.IsNullOrWhiteSpace(fields[8]) ? null : fields[8];
                    if (gateway != null && (!System.Net.IPAddress.TryParse(gateway, out System.Net.IPAddress? parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || System.Net.IPAddress.Any.Equals(parsed))) return null;
                    string[] dns = fields[9].Length == 0 ? Array.Empty<string>() : fields[9].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (dns.Any(x => !System.Net.IPAddress.TryParse(x, out _))) return null;
                    string[] ipv4Unicast = fields[11].Length == 0 ? Array.Empty<string>() : fields[11].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (ipv4Unicast.Any(x => !System.Net.IPAddress.TryParse(x, out System.Net.IPAddress? address) ||
                        address!.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)) return null;
                    result.Add((fields[0], fields[1], type, up == 1, speed, mtu, ipv4Index, ipv6Index, gateway, dns, ipv6UnicastCount, ipv4Unicast));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }
}
