using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsResolverCatalogService
{

    internal static IReadOnlyList<DnsResolverDefinition> ParseUpstreamSourcePhase(string source)
    {
        var native = FromNativeRows(RustNativeCore.TryParseDnsUpstream(source));
        if (native != null) return native;

        var list = new List<DnsResolverDefinition>();

        foreach (Match m in CreateUdpTcpRegex().Matches(source))
        {
            int port = m.Groups[3].Success && int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 53;
            list.Add(new DnsResolverDefinition(m.Groups[2].Value, m.Groups[1].Value, DnsResolverProtocol.UdpTcp, port));
        }

        foreach (Match m in CreateDohRegex().Matches(source))
        {
            string endpoint = m.Groups[1].Value;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) continue;
            list.Add(new DnsResolverDefinition(m.Groups[2].Value, endpoint, DnsResolverProtocol.Doh, uri.Port));
        }

        foreach (Match m in CreateDotRegex().Matches(source))
        {
            int port = m.Groups[4].Success && int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 853;
            list.Add(new DnsResolverDefinition(m.Groups[3].Value, m.Groups[1].Value, DnsResolverProtocol.Dot, port, m.Groups[2].Value));
        }

        foreach (Match m in CreateDoqRegex().Matches(source))
        {
            int port = m.Groups[4].Success && int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 853;
            string tls = m.Groups[3].Success && !string.IsNullOrWhiteSpace(m.Groups[3].Value) ? m.Groups[3].Value : m.Groups[1].Value;
            list.Add(new DnsResolverDefinition(m.Groups[2].Value, m.Groups[1].Value, DnsResolverProtocol.Doq, port, tls));
        }

        return list.Where(IsValid)
            .GroupBy(Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToArray();
    }
}

