using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class NetworkDiagnosticsService
{

    private static (bool Handled, NetworkLatencyReport Result, (string Target, int Samples, int IntervalMs) Key) MeasureNetworkGatePhase(string target, int samples, CancellationToken token, int intervalMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samples, 64);
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalMs, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(intervalMs, 2000);
        // Pacing is part of the result: never reuse a short health probe as
        // a longer latency/jitter benchmark (or vice versa).
        token.ThrowIfCancellationRequested();
        var key = (target, samples, intervalMs);
        lock (CacheLock)
            if (Cache.TryGetValue(key, out var entry) &&
                DateTime.UtcNow - entry.At < TimeSpan.FromSeconds(20))
                return (true, entry.Report, key);
        return (false, null!, key);
    }

    private static async Task<NetworkLatencyReport> MeasureNetworkFreshPhaseAsync(string target, int samples, int intervalMs, CancellationToken token, (string Target, int Samples, int IntervalMs) key)
    {
            bool exclusive = samples >= 10;
            bool benchmarkAcquired = false;
            int permitsHeld = 0;
            try
            {
                if (exclusive)
                {
                    await BenchmarkGate.WaitAsync(token).ConfigureAwait(false);
                    benchmarkAcquired = true;
                }
                await MeasureGate.WaitAsync(token).ConfigureAwait(false);
                permitsHeld++;
                if (exclusive)
                {
                    await MeasureGate.WaitAsync(token).ConfigureAwait(false);
                    permitsHeld++;
                }
                int generation;
                lock (CacheLock) generation = _generation;
                var values = new double[samples];
                int received = 0;
                int sent = 0;
                for (int i = 0; i < samples; i++)
                {
                    token.ThrowIfCancellationRequested();
                    sent++;
                    try
                    {
                        var sample = await MeasureSampleAsync(target, token).ConfigureAwait(false);
                        if (sample.Success) values[received++] = sample.RoundTripMs;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (PingException ex) { LogService.Info("network", $"Ping sample failed target={target}: {ex.Message}"); }
                    catch (InvalidOperationException ex) { LogService.Info("network", $"Ping sample transient-state failure target={target}: {ex.Message}"); }
                    if (i + 1 < samples && intervalMs > 0)
                        await Task.Delay(intervalMs, token).ConfigureAwait(false);
                }

                NetworkLatencyReport result;
                if (received == 0)
                    result = new NetworkLatencyReport(target, sent, 0, 0, 0, 0, 0, 100);
                else
                {
                    var summary = NetworkLatencySummaryPolicy.Summarize(values, received, sent);
                    result = new NetworkLatencyReport(target, sent, received,
                        summary.MinMs, summary.AvgMs, summary.MaxMs, summary.JitterMs,
                        summary.LossPercent);
                }
                lock (CacheLock)
                {
                    if (generation == _generation)
                    {
                        if (!Cache.ContainsKey(key) && Cache.Count >= CacheLimit)
                        {
                            // Eight entries only: trivial eviction, no permanent
                            // stale network reports retained after cache turnover.
                            var oldest = Cache.OrderBy(x => x.Value.At).First().Key;
                            Cache.Remove(oldest);
                        }
                        Cache[key] = (result, DateTime.UtcNow);
                    }
                }
                return result;
            }
            finally
            {
                if (permitsHeld > 0) MeasureGate.Release(permitsHeld);
                if (benchmarkAcquired) BenchmarkGate.Release();
            }
    }
}

