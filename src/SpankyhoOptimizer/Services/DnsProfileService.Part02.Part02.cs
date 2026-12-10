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
    // The snapshot already drops the 0.0.0.0 and 0.0.0.1 gateway placeholders, so
    // a reported gateway is the same condition the managed predicate checks, and
    // the DNS list keeps the order the operating system reports.
    private static string? TryNativeActiveDnsSummary()
    {
        var rows = RustNativeCore.TryGetMtuAdapterSnapshot();
        if (rows is not { Count: > 0 }) return null;
        var candidates = rows
            .Where(x => x.IsUp && x.Type is not (24 or 131))
            .Where(x => x.Gateway is { Length: > 0 })
            .Where(x =>
            {
                string identity = (x.Name + " " + x.Description).ToLowerInvariant();
                return !BlockedAdapterKeywords.Any(identity.Contains);
            })
            .Where(x => x.Ipv4Unicast.Any(value =>
                IPAddress.TryParse(value, out var address) && !IPAddress.IsLoopback(address)))
            .OrderByDescending(x => x.Speed)
            .ToList();
        if (candidates.Count == 0) return null;
        string[] servers = candidates[0].Dns;
        string dns = servers.Length == 0 ? "DHCP / nezjištěno" : string.Join(" / ", servers.Take(2));
        return $"{candidates[0].Name} • DNS {dns}";
    }

    // netsh wraps adapter names in quotes. Validate before preparing a
    // rollback snapshot or invoking ANY network command, including restore.
    private static bool IsSafeAdapterName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
        !name.Any(c => c == '"' || char.IsControl(c));

    // A rollback is a write boundary. Check the entire saved transaction and
    // ALL original adapter identities before changing even the first NIC.
    // Treat this local file as untrusted: malformed/old data cannot become
    // arbitrary netsh arguments or a partially applied recovery.
    private static DnsRollbackSnapshot ValidateRollbackSnapshot(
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

    internal static string GetActiveDnsSummary()
    {
        FaultInjectionService.ThrowIfInjected("dns.read");
        try
        {
            string? native = TryNativeActiveDnsSummary();
            if (native is not null) return native;
            var adapter = ActiveAdapters().FirstOrDefault();
            if (adapter == null) return "Aktuální DNS: adaptér nenalezen";
            string[] servers = adapter.GetIPProperties().DnsAddresses.Select(x => x.ToString()).ToArray();
            string dns = servers.Length == 0 ? "DHCP / nezjištěno" : string.Join(" / ", servers.Take(2));
            return $"{adapter.Name} • DNS {dns}";
        }
        catch { return "Aktuální DNS: nelze načíst"; }
    }

    internal static async Task<DnsApplyResult> ApplyServersAsync(
        IReadOnlyList<string> ipv4,
        IReadOnlyList<string> ipv6,
        CancellationToken token = default)
    {
        await FaultInjectionService.InjectAsync("dns.apply", token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        string[] v4 = ValidateDnsAddresses(ipv4, AddressFamily.InterNetwork);
        string[] v6 = ValidateDnsAddresses(ipv6, AddressFamily.InterNetworkV6);

        if (v4.Length == 0 && v6.Length == 0)
            throw new InvalidOperationException("Nebyla vybrána žádná použitelná DNS adresa.");

        var adapters = ActiveAdapters().ToArray();
        if (adapters.Length == 0)
            throw new InvalidOperationException("Nenalezen žádný aktivní síťový adaptér.");
        if (adapters.Any(adapter => !IsSafeAdapterName(adapter.Name)) ||
            adapters.Select(adapter => adapter.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != adapters.Length)
            throw new InvalidOperationException("DNS: neplatný nebo duplicitní název cílového adaptéru.");

        await SaveRollbackSnapshotAsync(adapters, token);

        foreach (var adapter in adapters)
        {
            string[] ordered = v4.Concat(v6).ToArray();
            await RunNetshAsync(
                $"dnsclient set dnsserver name=\"{adapter.Name}\" source=static address={ordered[0]} validate=no",
                token);

            for (int i = 1; i < ordered.Length; i++)
            {
                await RunNetshAsync(
                    $"dnsclient add dnsserver name=\"{adapter.Name}\" address={ordered[i]} index={i + 1} validate=no",
                    token);
            }
        }

        // A resolver-cache flush is the whole of what `ipconfig /flushdns` does, so
        // one API call replaces the process; a refusal keeps the tool path.
        if (!RustNativeCore.TryFlushDnsCache(out int flushCode) || flushCode != 0)
            await PrivilegedProcessRunner.RunAsync("ipconfig.exe", "/flushdns", TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        await Task.Delay(350, token);

        string[] expected = v4.Concat(v6).ToArray();
        var readback = ActiveAdapters().Select(adapter =>
            new DnsAdapterSnapshot(adapter.Name, adapter.GetIPProperties().DnsAddresses
                .Select(x => x.ToString())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray())).ToArray();
        string[] verified = VerifyAppliedAdapterReadback(
            adapters.Select(adapter => adapter.Name), expected, readback);

        return new DnsApplyResult(v4, v6, verified);
    }

    internal static async Task<string> RollbackAsync(CancellationToken token = default)
    {
        if (!File.Exists(RollbackPath))
            throw new InvalidOperationException("Není uložená předchozí DNS konfigurace.");

        string json = await File.ReadAllTextAsync(RollbackPath, token);
        var snapshot = ValidateRollbackSnapshot(
            JsonSerializer.Deserialize<DnsRollbackSnapshot>(json),
            NetworkInterface.GetAllNetworkInterfaces().Select(adapter => adapter.Name));
        token.ThrowIfCancellationRequested();

        foreach (var adapter in snapshot.Adapters)
        {
            token.ThrowIfCancellationRequested();
            string[] servers = adapter.Servers.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            if (servers.Length == 0)
            {
                await RunNetshAsync($"dnsclient set dnsserver name=\"{adapter.Name}\" source=dhcp", token);
                continue;
            }

            await RunNetshAsync(
                $"dnsclient set dnsserver name=\"{adapter.Name}\" source=static address={servers[0]} validate=no",
                token);

            for (int i = 1; i < servers.Length; i++)
                await RunNetshAsync(
                    $"dnsclient add dnsserver name=\"{adapter.Name}\" address={servers[i]} index={i + 1} validate=no",
                    token);
        }

        // A resolver-cache flush is the whole of what `ipconfig /flushdns` does, so
        // one API call replaces the process; a refusal keeps the tool path.
        if (!RustNativeCore.TryFlushDnsCache(out int flushCode) || flushCode != 0)
            await PrivilegedProcessRunner.RunAsync("ipconfig.exe", "/flushdns", TimeSpan.FromSeconds(15), token).ConfigureAwait(false);

        // Static snapshots must match after rollback. DHCP snapshots intentionally skip
        // exact server comparison because the lease can legitimately return different resolvers.
        // Windows happily ships two adapters under one FriendlyName (two "Ethernet" lanes
        // are common), so first-wins grouping is used here; a bare ToDictionary would throw
        // ArgumentException in the middle of the rollback, after netsh already wrote
        // adapters, leaving DNS half-restored with no error path past the duplicate.
        var currentAdapters = NetworkInterface.GetAllNetworkInterfaces()
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in snapshot.Adapters)
        {
            string[] expected = adapter.Servers.Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (expected.Length == 0) continue;
            if (!currentAdapters.TryGetValue(adapter.Name, out var currentAdapter))
                throw new InvalidOperationException($"DNS rollback read-back: adaptér {adapter.Name} nebyl nalezen.");
            string[] current = currentAdapter.GetIPProperties().DnsAddresses
                .Select(x => x.ToString())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!ResolversMatchExpectedOrder(expected, current))
                throw new InvalidOperationException(
                    $"DNS rollback read-back nepotvrdil snapshot na adaptéru {adapter.Name}. Aktuálně: {string.Join(", ", current)}");
            string[] unexpected = FindUnexpectedResolvers(expected, current);
            if (unexpected.Length > 0)
                throw new InvalidOperationException(
                    $"DNS rollback read-back našel neočekávaný resolver na adaptéru {adapter.Name}: {string.Join(", ", unexpected)}");
        }

        return $"Předchozí DNS konfigurace obnovena a ověřena ({snapshot.CapturedAtUtc.ToLocalTime():g}).";
    }

    private static async Task SaveRollbackSnapshotAsync(NetworkInterface[] adapters, CancellationToken token)
    {
        Directory.CreateDirectory(LogService.Root);
        var snapshot = new DnsRollbackSnapshot(
            DateTime.UtcNow,
            adapters.Select(a => new DnsAdapterSnapshot(
                a.Name,
                a.GetIPProperties().DnsAddresses.Select(x => x.ToString()).ToArray())).ToArray());

        await WriteSnapshotAtomicallyAsync(RollbackPath,
            JsonSerializer.Serialize(snapshot, IndentedJson), token);
    }

    private static async Task WriteSnapshotAtomicallyAsync(
        string path, string json, CancellationToken token)
    {
        // Keep the last complete rollback until the new file is fully written.
        // A same-directory atomic replacement avoids truncated JSON on cancel.
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            await AtomicFileService.WriteDurableTempAsync(pending, json, token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(pending)) File.Delete(pending); }
            catch (IOException) { /* Preserve original failure; next attempt uses unique filename. */ }
        }
    }

    private static async Task RunNetshAsync(string args, CancellationToken token)
    {
        var result = await PrivilegedProcessRunner.RunAsync("netsh.exe", args, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException($"netsh {args} selhal: {result.StdErr}{result.StdOut}");
    }
}
