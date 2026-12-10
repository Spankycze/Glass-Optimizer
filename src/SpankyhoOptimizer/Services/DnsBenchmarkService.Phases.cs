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

    private static async Task<IReadOnlyList<DnsBenchmarkResult>> RunTwoStageAsyncPhase(IProgress<DnsBenchmarkProgress>? progress, CancellationToken token, int shortlistLimit, DnsBenchmarkRunOptions? fullOptions, (DnsResolverDefinition Server, QueryResult Result)[] preflight)
    {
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
}
