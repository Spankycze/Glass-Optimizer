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

    private static DnsRollbackSnapshot ValidateRollbackSnapshotPhase(
        DnsRollbackSnapshot? source, IEnumerable<string> currentAdapterNames)
    {
        if (source?.Adapters is not { Length: > 0 and <= 32 })
            throw new InvalidOperationException("DNS rollback: prázdný nebo neplatný snapshot.");
        var existing = new HashSet<string>(currentAdapterNames,
            StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validated = new List<DnsAdapterSnapshot>(source.Adapters.Length);
        foreach (DnsAdapterSnapshot adapter in source.Adapters)
        {
            if (adapter == null || !IsSafeAdapterName(adapter.Name) ||
                !visited.Add(adapter.Name) || !existing.Contains(adapter.Name))
                throw new InvalidOperationException(
                    "DNS rollback: neplatný, duplicitní nebo chybějící adaptér.");
            if (adapter.Servers == null || adapter.Servers.Length > 16)
                throw new InvalidOperationException(
                    "DNS rollback: neplatný seznam původních resolverů.");
            var servers = new List<string>(adapter.Servers.Length);
            foreach (string value in adapter.Servers)
            {
                if (string.IsNullOrWhiteSpace(value) ||
                    !IPAddress.TryParse(value, out var ip) ||
                    ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                    ip.Equals(IPAddress.Broadcast) || ip.IsIPv6Multicast ||
                    (ip.AddressFamily == AddressFamily.InterNetwork &&
                     !string.Equals(value, ip.ToString(), StringComparison.Ordinal)))
                    throw new InvalidOperationException(
                        "DNS rollback: neplatná původní DNS adresa.");
                string normalized = ip.ToString();
                if (!servers.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    servers.Add(normalized);
            }
            validated.Add(new DnsAdapterSnapshot(adapter.Name, servers.ToArray()));
        }
        return new DnsRollbackSnapshot(source.CapturedAtUtc, validated.ToArray());
    }
}

