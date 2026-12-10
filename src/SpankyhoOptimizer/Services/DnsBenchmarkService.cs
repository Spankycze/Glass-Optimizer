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

internal enum DnsResolverProtocol { UdpTcp, Doh, Dot, Doq }

internal sealed record DnsResolverDefinition(
    string Provider,
    string Address,
    DnsResolverProtocol Protocol,
    int Port,
    string TlsHost = "")
{
    internal string EndpointDisplay => Protocol switch
    {
        DnsResolverProtocol.Doh => Address,
        DnsResolverProtocol.Dot => $"{Address}:{Port}",
        DnsResolverProtocol.Doq => $"{Address}:{Port}",
        _ => Address
    };
}

internal sealed record DnsBenchmarkResult(
    string Name,
    string Address,
    DnsResolverProtocol Protocol,
    double? CachedMs,
    double? UncachedMs,
    double? DotComMs,
    double BestMs,
    double MinMs,
    double MaxMs,
    double JitterMs,
    int Successful,
    int Attempts,
    bool SupportsDnssec,
    bool RedirectsNxDomain,
    string? Error)
{
    internal bool IsAlive => CachedMs.HasValue || UncachedMs.HasValue || DotComMs.HasValue;
    internal double Reliability => Attempts == 0 ? 0 : (double)Successful / Attempts;
    internal double AverageMs => new double?[] { CachedMs, UncachedMs, DotComMs }.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty(double.MaxValue).Average();
    internal double OverallScore
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Error) || !IsAlive || RedirectsNxDomain || double.IsInfinity(AverageMs) || double.IsNaN(AverageMs)) return 0;
            double latency = 1d / (1d + AverageMs / 20d);
            double stability = 1d / (1d + Math.Max(0, JitterMs) / 10d);
            double dnssec = SupportsDnssec ? 1d : 0d;
            double clean = RedirectsNxDomain ? 0d : 1d;
            return Math.Round((latency * 45d) + (stability * 25d) + (Reliability * 15d) + (dnssec * 10d) + (clean * 5d), 1);
        }
    }

    internal string HealthStatus
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Error)) return Error;
            if (RedirectsNxDomain) return "Hijacking / NXDOMAIN redirect";
            if (!IsAlive)
            {
                if (Protocol is DnsResolverProtocol.Dot or DnsResolverProtocol.Doq) return "TLS/QUIC nebo timeout";
                if (Protocol == DnsResolverProtocol.Doh) return "DoH/HTTP nebo timeout";
                if (IPAddress.TryParse(Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6) return "IPv6 nedostupné / timeout";
                return "Timeout / bez odpovědi";
            }
            if (!SupportsDnssec) return "DNSSEC neověřen";
            if (Reliability < 0.8) return "Nestabilní";
            return "Healthy";
        }
    }
}

internal sealed record DnsBenchmarkProgress(
    int Completed,
    int Total,
    string CurrentName,
    string CurrentAddress,
    DnsBenchmarkResult? Result,
    int CompletedQueries = 0,
    int TotalQueries = 0,
    string Phase = "");

internal sealed record DnsBenchmarkRunOptions(
    int TimeoutMs = 2500,
    int Concurrency = 8,
    int AttemptsPerProbe = 3,
    bool EnableDnssec = true,
    bool EnableHijack = true);

internal static partial class DnsBenchmarkService
{
    private static readonly HttpClient DohClient = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly string[] CachedDomains = ["google.com", "apple.com", "microsoft.com"];
    private static readonly object ResultCacheLock = new();
    private static IReadOnlyList<DnsBenchmarkResult>? _cachedResults;
    private static DateTime _cachedResultsUtc;
    private static readonly TimeSpan ResultCacheTtl = TimeSpan.FromMinutes(2);
    private const string DnssecBroken = "dnssec-failed.org";
    private const string DnssecControl = "iana.org";

    internal static async Task<IReadOnlyList<DnsBenchmarkResult>> RunAsync(
        IProgress<DnsBenchmarkProgress>? progress = null,
        CancellationToken token = default,
        bool force = false)
    {
        if (!force)
        {
            lock (ResultCacheLock)
            {
                if (_cachedResults != null && DateTime.UtcNow - _cachedResultsUtc < ResultCacheTtl)
                    return _cachedResults;
            }
        }

        var results = await RunTwoStageAsync(progress, token).ConfigureAwait(false);
        lock (ResultCacheLock)
        {
            _cachedResults = results.ToArray();
            _cachedResultsUtc = DateTime.UtcNow;
        }
        return results;
    }

    internal static void InvalidateCache()
    {
        lock (ResultCacheLock)
        {
            _cachedResults = null;
            _cachedResultsUtc = default;
        }
    }

    internal static Task<IReadOnlyList<DnsBenchmarkResult>> RunSmokeAsync(CancellationToken token = default)
        => RunTwoStageAsync(
            null,
            token,
            preflightLimit: 24,
            shortlistLimit: 8,
            fullOptions: new DnsBenchmarkRunOptions(1200, 4, 1, true, true));

    internal static Task<DnsBenchmarkResult> RetestUdpAsync(
        string name,
        string address,
        CancellationToken token = default)
    {
        var server = new DnsResolverDefinition(name, address, DnsResolverProtocol.UdpTcp, 53);
        return BenchmarkOneAsync(server, new DnsBenchmarkRunOptions(1500, 1, 2, true, true), _ => { }, token);
    }

    private static async Task<IReadOnlyList<DnsBenchmarkResult>> RunTwoStageAsync(
        IProgress<DnsBenchmarkProgress>? progress,
        CancellationToken token,
        int? preflightLimit = null,
        int shortlistLimit = 60,
        DnsBenchmarkRunOptions? fullOptions = null)
    {
        var all = (await DnsResolverCatalogService.GetServersAsync(token).ConfigureAwait(false)).ToArray();
        var catalog = preflightLimit.HasValue ? all.Take(preflightLimit.Value).ToArray() : all;
        if (catalog.Length == 0) return Array.Empty<DnsBenchmarkResult>();

        var preflight = new (DnsResolverDefinition Server, QueryResult Result)[catalog.Length];
        using var gate = new SemaphoreSlim(24);
        int completed = 0;

        var tasks = Enumerable.Range(0, catalog.Length).Select(async i =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var server = catalog[i];
                var result = await QueryAsync(server, "google.com", 1, 1200, token).ConfigureAwait(false);
                preflight[i] = (server, result);
                int done = Interlocked.Increment(ref completed);
                progress?.Report(new DnsBenchmarkProgress(
                    done, catalog.Length, server.Provider, server.EndpointDisplay, null,
                    done, catalog.Length, "preflight"));
            }
            finally { gate.Release(); }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var shortlisted = preflight
            .Where(x => x.Result.Success)
            .OrderBy(x => x.Result.Milliseconds)
            .Take(Math.Max(1, shortlistLimit))
            .Select(x => x.Server)
            .ToArray();

        var shortlistKeys = shortlisted.Select(ServerKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var excluded = preflight
            .Where(x => !shortlistKeys.Contains(ServerKey(x.Server)))
            .Select(x =>
            {
                bool ok = x.Result.Success;
                double ms = ok ? x.Result.Milliseconds : double.MaxValue;
                string reason = ok ? "Předvýběr – mimo TOP 60" : PreflightFailure(x.Server);
                return new DnsBenchmarkResult(
                    x.Server.Provider, x.Server.EndpointDisplay, x.Server.Protocol,
                    ok ? ms : null, null, null,
                    ms, ms, ms, 0,
                    ok ? 1 : 0, 1, false, false, reason);
            })
            .ToArray();

        if (shortlisted.Length == 0)
            return excluded;

        var full = await RunInternalAsync(
            null,
            fullOptions ?? new DnsBenchmarkRunOptions(),
            progress,
            token,
            shortlisted).ConfigureAwait(false);

        return full
            .Concat(excluded)
            .OrderBy(x => x.IsAlive ? 0 : 1)
            .ThenBy(x => x.RedirectsNxDomain ? 1 : 0)
            .ThenByDescending(x => x.OverallScore)
            .ThenBy(x => x.AverageMs)
            .ToArray();
    }

    private static string ServerKey(DnsResolverDefinition x) =>
        $"{x.Protocol}|{x.Address}|{x.Port}|{x.TlsHost}";

    private static string PreflightFailure(DnsResolverDefinition server)
    {
        if (server.Protocol is DnsResolverProtocol.Dot or DnsResolverProtocol.Doq)
            return "Předvýběr – TLS/QUIC nebo timeout";
        if (server.Protocol == DnsResolverProtocol.Doh)
            return "Předvýběr – DoH/HTTP nebo timeout";
        if (IPAddress.TryParse(server.Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            return "Předvýběr – IPv6 nedostupné / timeout";
        return "Předvýběr – timeout / bez odpovědi";
    }


    private sealed record QueryResult(bool TransportOk, bool Success, int Rcode, double Milliseconds);


}
