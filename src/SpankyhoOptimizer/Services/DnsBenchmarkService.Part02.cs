using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsBenchmarkService
{

    private static async Task<DnsBenchmarkResult> BenchmarkOneAsync(
        DnsResolverDefinition server,
        DnsBenchmarkRunOptions options,
        Action<string> tick,
        CancellationToken token)
    {
        int ok = 0, attempts = 0;
        double best = double.MaxValue;
        var allSamples = new List<double>(options.AttemptsPerProbe * 3);

        async Task<double?> ProbeAsync(string domain, ushort type, string phase)
        {
            var samples = new List<double>();
            for (int i = 0; i < options.AttemptsPerProbe; i++)
            {
                token.ThrowIfCancellationRequested();
                attempts++;
                var r = await QueryAsync(server, domain, type, options.TimeoutMs, token).ConfigureAwait(false);
                tick(phase);
                if (r.Success)
                {
                    ok++;
                    samples.Add(r.Milliseconds);
                    allSamples.Add(r.Milliseconds);
                    best = Math.Min(best, r.Milliseconds);
                }
            }
            return samples.Count == 0 ? null : samples.Average();
        }

        double? cached = null;
        var cachedSamples = new List<double>();
        for (int i = 0; i < options.AttemptsPerProbe; i++)
        {
            attempts++;
            var r = await QueryAsync(server, CachedDomains[i % CachedDomains.Length], 1, options.TimeoutMs, token).ConfigureAwait(false);
            tick("cached");
            if (r.Success) { ok++; cachedSamples.Add(r.Milliseconds); allSamples.Add(r.Milliseconds); best = Math.Min(best, r.Milliseconds); }
        }
        if (cachedSamples.Count > 0) cached = cachedSamples.Average();

        var uncachedSamples = new List<double>();
        for (int i = 0; i < options.AttemptsPerProbe; i++)
        {
            attempts++;
            string domain = $"{Guid.NewGuid():N}.com";
            var r = await QueryAsync(server, domain, 1, options.TimeoutMs, token).ConfigureAwait(false);
            tick("uncached");
            if (r.Success) { ok++; uncachedSamples.Add(r.Milliseconds); allSamples.Add(r.Milliseconds); best = Math.Min(best, r.Milliseconds); }
        }
        double? uncached = uncachedSamples.Count == 0 ? null : uncachedSamples.Average();

        double? dotcom = await ProbeAsync("com", 2, "dotcom").ConfigureAwait(false);

        bool dnssec = false;
        if (options.EnableDnssec)
        {
            bool brokenServFail = false, controlOk = false;
            for (int i = 0; i < options.AttemptsPerProbe; i++)
            {
                attempts++;
                var broken = await QueryAsync(server, DnssecBroken, 1, options.TimeoutMs, token).ConfigureAwait(false);
                tick("dnssec-broken");
                if (broken.TransportOk) { ok++; brokenServFail |= broken.Rcode == 2; }
                attempts++;
                var control = await QueryAsync(server, DnssecControl, 1, options.TimeoutMs, token).ConfigureAwait(false);
                tick("dnssec-control");
                if (control.Success) { ok++; controlOk = true; }
            }
            dnssec = brokenServFail && controlOk;
        }
        bool redirects = false;
        if (options.EnableHijack)
        {
            int hijackCount = Math.Max(3, options.AttemptsPerProbe);
            for (int i = 0; i < hijackCount; i++)
            {
                attempts++;
                string invalid = $"{Guid.NewGuid():N}.invalid";
                var r = await QueryAsync(server, invalid, 1, options.TimeoutMs, token).ConfigureAwait(false);
                tick("hijack");
                if (r.TransportOk)
                {
                    ok++;
                    if (r.Rcode == 0) redirects = true;
                }
            }
        }

        double min = allSamples.Count == 0 ? double.MaxValue : allSamples.Min();
        double max = allSamples.Count == 0 ? double.MaxValue : allSamples.Max();
        double jitter = 0;
        if (allSamples.Count > 1)
        {
            double mean = allSamples.Average();
            jitter = Math.Sqrt(allSamples.Sum(x => Math.Pow(x - mean, 2)) / allSamples.Count);
        }

        return new DnsBenchmarkResult(
            server.Provider, server.EndpointDisplay, server.Protocol,
            cached, uncached, dotcom,
            best, min, max, jitter, ok, attempts, dnssec, redirects, null);
    }


}
