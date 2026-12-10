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

    private static async Task<IReadOnlyList<DnsBenchmarkResult>> RunInternalAsyncPhase(
        int? maxServers,
        DnsBenchmarkRunOptions options,
        IProgress<DnsBenchmarkProgress>? progress,
        CancellationToken token,
        IReadOnlyList<DnsResolverDefinition>? selectedServers = null)
    {
        IReadOnlyList<DnsResolverDefinition> catalog = selectedServers
            ?? await DnsResolverCatalogService.GetServersAsync(token).ConfigureAwait(false);
        var servers = maxServers.HasValue ? catalog.Take(maxServers.Value).ToArray() : catalog.ToArray();
        if (servers.Length == 0) return Array.Empty<DnsBenchmarkResult>();

        int perServerQueries = (options.AttemptsPerProbe * 3)
            + (options.EnableDnssec ? options.AttemptsPerProbe * 2 : 0)
            + (options.EnableHijack ? Math.Max(3, options.AttemptsPerProbe) : 0);
        int totalQueries = servers.Length * perServerQueries;
        int completedQueries = 0;
        int completedServers = 0;
        var sw = Stopwatch.StartNew();

        using var gate = new SemaphoreSlim(Math.Clamp(options.Concurrency, 1, 16));
        var tasks = servers.Select(async server =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                void Tick(string phase)
                {
                    int q = Interlocked.Increment(ref completedQueries);
                    progress?.Report(new DnsBenchmarkProgress(
                        Volatile.Read(ref completedServers), servers.Length,
                        server.Provider, server.EndpointDisplay, null,
                        q, totalQueries, phase));
                }

                var result = await BenchmarkOneAsync(server, options, Tick, token).ConfigureAwait(false);
                int done = Interlocked.Increment(ref completedServers);
                progress?.Report(new DnsBenchmarkProgress(
                    done, servers.Length, server.Provider, server.EndpointDisplay, result,
                    Volatile.Read(ref completedQueries), totalQueries, "done"));
                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                int done = Interlocked.Increment(ref completedServers);
                return new DnsBenchmarkResult(server.Provider, server.EndpointDisplay, server.Protocol,
                    null, null, null, double.MaxValue, double.MaxValue, double.MaxValue, double.MaxValue,
                    0, perServerQueries, false, false, ex.Message);
            }
            finally { gate.Release(); }
        }).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        LogService.Info("network", $"DNS_BENCHMARK_COMPLETE servers={servers.Length} queries={completedQueries} elapsedMs={sw.ElapsedMilliseconds}");
        return results
            .OrderBy(x => x.IsAlive ? 0 : 1)
            .ThenBy(x => x.RedirectsNxDomain ? 1 : 0)
            .ThenByDescending(x => x.OverallScore)
            .ThenBy(x => x.AverageMs)
            .ToArray();
    }
}

