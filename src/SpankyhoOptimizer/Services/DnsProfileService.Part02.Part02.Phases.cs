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

    internal static async Task<string> RollbackAsyncPhase(CancellationToken token = default)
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
}

