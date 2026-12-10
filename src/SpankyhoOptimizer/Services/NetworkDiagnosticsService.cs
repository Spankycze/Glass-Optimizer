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
        var (gateHandled, gateResult, key) = MeasureNetworkGatePhase(target, samples, token, intervalMs);
        if (gateHandled) return gateResult;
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

            return await MeasureNetworkFreshPhaseAsync(target, samples, intervalMs, token, key);
        }
        finally
        {
            if (keyedAcquired) keyGate.Semaphore.Release();
            ReturnKeyGate(key, keyGate);
        }
    }


}
