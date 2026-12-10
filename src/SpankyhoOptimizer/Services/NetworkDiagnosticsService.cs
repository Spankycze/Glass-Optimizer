using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record NetworkLatencyReport(
    string Target, int Sent, int Received,
    double MinMs, double AvgMs, double MaxMs,
    double JitterMs, double LossPercent);

public static partial class NetworkDiagnosticsService
{
    private static readonly object CacheLock = new();
    // Independent targets/pacing may overlap, but at most two real ping
    // sessions run together. Same-key callers serialize and reuse the result.
    private static readonly SemaphoreSlim MeasureGate = new(2, 2);
    // Longer 10+ sample latency/jitter trials must not share the wire with a
    // dashboard health probe: reserve both slots for the benchmark. Serialize
    // benchmark reservations to prevent two jobs each holding one slot.
    private static readonly SemaphoreSlim BenchmarkGate = new(1, 1);
    private sealed class KeyGate
    {
        internal readonly SemaphoreSlim Semaphore = new(1, 1);
        internal int Users;
    }
    private static readonly Dictionary<(string Target, int Samples, int IntervalMs), KeyGate>
        KeyGates = new();

    private static KeyGate RentKeyGate((string Target, int Samples, int IntervalMs) key)
    {
        lock (CacheLock)
        {
            if (!KeyGates.TryGetValue(key, out var gate))
            {
                gate = new KeyGate();
                KeyGates.Add(key, gate);
            }
            gate.Users++;
            return gate;
        }
    }

    private static void ReturnKeyGate((string Target, int Samples, int IntervalMs) key, KeyGate gate)
    {
        lock (CacheLock)
        {
            if (--gate.Users == 0)
            {
                KeyGates.Remove(key);
                gate.Semaphore.Dispose();
            }
        }
    }
    // UI cards, network diagnosis and tuning benchmarks request different
    // sample counts/pacing. A single-slot cache made them evict each other.
    // Bound entries to avoid a growing cache for arbitrary user targets.
    private static readonly Dictionary<(string Target, int Samples, int IntervalMs),
        (NetworkLatencyReport Report, DateTime At)> Cache = new();
    private const int CacheLimit = 8;
    private static int _generation;

    public static async Task<NetworkLatencyReport> MeasureAsync(
        string target = "1.1.1.1", int samples = 8,
        CancellationToken token = default, int intervalMs = 80)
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
                return entry.Report;

        // A fresh measurement rents a transient per-key gate. Unlike a
        // dictionary of permanent semaphores, idle keys consume no handles.
        // Shared cache hits avoid allocating a gate entirely.
        var keyGate = RentKeyGate(key);
        bool keyedAcquired = false;
        try
        {
            await keyGate.Semaphore.WaitAsync(token).ConfigureAwait(false);
            keyedAcquired = true;
            lock (CacheLock)
                if (Cache.TryGetValue(key, out var existing) &&
                    DateTime.UtcNow - existing.At < TimeSpan.FromSeconds(20))
                    return existing.Report;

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
        finally
        {
            if (keyedAcquired) keyGate.Semaphore.Release();
            ReturnKeyGate(key, keyGate);
        }
    }


}
