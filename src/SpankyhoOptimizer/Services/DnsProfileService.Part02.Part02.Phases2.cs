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

    internal static async Task<DnsApplyResult> ApplyServersAsyncPhase(CancellationToken token, string[] v4, string[] v6, System.Net.NetworkInformation.NetworkInterface[] adapters)
    {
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
}
