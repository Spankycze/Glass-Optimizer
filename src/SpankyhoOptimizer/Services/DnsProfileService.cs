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

internal sealed record DnsAdapterSnapshot(string Name, string[] Servers);
internal sealed record DnsRollbackSnapshot(DateTime CapturedAtUtc, DnsAdapterSnapshot[] Adapters);
internal sealed record DnsApplyResult(string[] IPv4, string[] IPv6, string[] VerifiedAdapters)
{
    internal string Primary => IPv4.Concat(IPv6).FirstOrDefault() ?? "—";
    internal string Secondary => IPv4.Concat(IPv6).Skip(1).FirstOrDefault() ?? "—";
}

internal static partial class DnsProfileService
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private static readonly string RollbackPath = Path.Combine(LogService.Root, "dns-rollback.json");

    // Validate every submitted resolver before saving the rollback snapshot or
    // invoking netsh. In particular, do not silently pass an IPv6 resolver to
    // the IPv4 slot (or vice versa) and risk a partial adapter update.
    private static string[] ValidateDnsAddresses(
        IReadOnlyList<string> addresses, AddressFamily expectedFamily)
    {
        var validated = new List<string>(2);
        foreach (string raw in addresses)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string candidate = raw.Trim();
            if (!IPAddress.TryParse(candidate, out IPAddress? parsed) ||
                parsed.AddressFamily != expectedFamily ||
                parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.IPv6Any) ||
                parsed.Equals(IPAddress.Broadcast) || parsed.IsIPv6Multicast ||
                (expectedFamily == AddressFamily.InterNetwork &&
                 !string.Equals(candidate, parsed.ToString(), StringComparison.Ordinal)))
                throw new ArgumentException($"Neplatná {(expectedFamily == AddressFamily.InterNetwork ? "IPv4" : "IPv6")} DNS adresa: {candidate}");
            string normalized = parsed.ToString();
            if (!validated.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                validated.Add(normalized);
        }
        return validated.Take(2).ToArray();
    }

    internal static string[] FindUnexpectedResolvers(
        IEnumerable<string> expected,
        IEnumerable<string> current)
    {
        var expectedSet = expected
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => IPAddress.Parse(x))
            .ToArray();
        var expectedFamilies = expectedSet.Select(x => x.AddressFamily).Distinct().ToHashSet();
        return current
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(x =>
            {
                if (!IPAddress.TryParse(x, out var ip)) return true;
                // Ignore current resolvers from address families not modified by expected.
                if (!expectedFamilies.Contains(ip.AddressFamily)) return false;
                return !expected.Contains(x, StringComparer.OrdinalIgnoreCase);
            })
            .ToArray();
    }

    // Resolver priority is part of what the write path promises: 'set dnsserver
    // address=' installs the primary and 'add dnsserver index=N' appends the
    // rest, and the UI states "Primární DNS: …". A set-membership read-back
    // therefore accepted a swapped pair, reporting success for a configuration
    // whose first DNS query actually goes to another resolver. Only the families
    // the plan touches take part in the comparison, exactly like the leak check.
    internal static bool ResolversMatchExpectedOrder(
        IReadOnlyList<string> expected, string[] current)
    {
        var families = new HashSet<AddressFamily>();
        foreach (string value in expected)
            if (IPAddress.TryParse(value, out var wanted)) families.Add(wanted.AddressFamily);
        if (families.Count == 0) return expected.Count == 0;

        var actual = new List<string>(expected.Count + 1);
        foreach (string value in current)
        {
            if (string.IsNullOrWhiteSpace(value) || !IPAddress.TryParse(value, out var ip)) continue;
            if (!families.Contains(ip.AddressFamily)) continue;
            if (!actual.Contains(value, StringComparer.OrdinalIgnoreCase)) actual.Add(value);
        }
        if (actual.Count != expected.Count) return false;
        for (int i = 0; i < actual.Count; i++)
        {
            if (!string.Equals(actual[i], expected[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    // Verify the same adapters that were actually modified, not whichever
    // adapters happen to be active by the time netsh/flushdns has finished.
    // An adapter disappearing must never produce a false successful apply.
    private static string[] VerifyAppliedAdapterReadback(
        IEnumerable<string> targetAdapterNames, IReadOnlyList<string> expectedResolvers,
        IEnumerable<DnsAdapterSnapshot> observedAdapters)
    {
        string[] targets = targetAdapterNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (targets.Length == 0)
            throw new InvalidOperationException("DNS read-back: žádný cílový adaptér.");
        var observed = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (DnsAdapterSnapshot adapter in observedAdapters)
        {
            if (!targets.Contains(adapter.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!observed.TryAdd(adapter.Name, adapter.Servers))
                throw new InvalidOperationException("DNS read-back: duplicitní adaptér " + adapter.Name);
        }
        var verified = new List<string>(targets.Length);
        foreach (string adapterName in targets)
        {
            if (!observed.TryGetValue(adapterName, out string[]? current))
                throw new InvalidOperationException("DNS read-back: původní adaptér zmizel: " + adapterName);
            if (!ResolversMatchExpectedOrder(expectedResolvers, current))
                throw new InvalidOperationException(
                    $"Read-back nepotvrdil DNS na adaptéru {adapterName}. Aktuálně: {string.Join(", ", current)}");
            string[] unexpected = FindUnexpectedResolvers(expectedResolvers, current);
            if (unexpected.Length > 0)
                throw new InvalidOperationException(
                    $"DNS fallback/leak kontrola našla na adaptéru {adapterName} neočekávaný resolver: {string.Join(", ", unexpected)}");
            verified.Add($"{adapterName}: {string.Join(", ", current)}");
        }
        return verified.ToArray();
    }


    private static string[] BlockedAdapterKeywords { get; } =
        { "wfp", "lightweight filter", "filter-", "hyper-v", "vethernet", "virtual", "vpn", "wireguard", "tap", "tun", "loopback", "bluetooth" };


    internal static bool HasRollbackSnapshot => File.Exists(RollbackPath);


}
