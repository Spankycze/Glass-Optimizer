using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    // an authorization token at the point of a service mutation.
    internal static bool MayReuseProbeCache(bool requireFresh) => !requireFresh;

    // Only two boolean probe families exist today. Keep a fixed memory bound:
    // forcing a fresh read when the oldest entry is evicted is safer than
    // indefinitely retaining stale classification from removed services.
    internal static void StoreBoundedProbe(
        Dictionary<string, (long CollectedStamp, bool Value)> cache,
        string key, bool value, long stamp, int maxEntries = 256)
    {
        if (maxEntries < 1 || stamp <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxEntries),
                "Monotonic probe stamp and capacity must be positive.");
        if (!cache.ContainsKey(key) && cache.Count >= maxEntries)
        {
            string? oldestKey = null;
            long oldestStamp = long.MaxValue;
            foreach (var entry in cache)
            {
                if (entry.Value.CollectedStamp < oldestStamp)
                {
                    oldestStamp = entry.Value.CollectedStamp;
                    oldestKey = entry.Key;
                }
            }
            if (oldestKey != null) cache.Remove(oldestKey);
        }
        cache[key] = (stamp, value);
    }

    internal static bool IsMonotonicProbeFresh(
        long collectedStamp, long nowStamp, long frequency, TimeSpan ttl)
    {
        if (RustNativeCore.TryIsWithinMonotonicInterval(collectedStamp, nowStamp, frequency, ttl, out bool fresh))
            return fresh;
        return collectedStamp > 0 && nowStamp >= collectedStamp && frequency > 0 &&
            ttl > TimeSpan.Zero &&
            (nowStamp - (double)collectedStamp) / frequency < ttl.TotalSeconds;
    }

    internal static string RunMonotonicProbeCacheSmoke()
    {
        const long frequency = 10_000;
        const long stored = 100_000;
        long thirtySeconds = stored + 30 * frequency;
        long tenMinutes = stored + 10 * 60 * frequency;
        if (!IsMonotonicProbeFresh(stored, stored, frequency, TimeSpan.FromSeconds(30)) ||
            !IsMonotonicProbeFresh(stored, thirtySeconds - 1, frequency,
                TimeSpan.FromSeconds(30)) ||
            IsMonotonicProbeFresh(stored, thirtySeconds, frequency,
                TimeSpan.FromSeconds(30)) ||
            !IsMonotonicProbeFresh(stored, tenMinutes - 1, frequency,
                TimeSpan.FromMinutes(10)) ||
            IsMonotonicProbeFresh(stored, tenMinutes, frequency,
                TimeSpan.FromMinutes(10)) ||
            IsMonotonicProbeFresh(stored, stored - 1, frequency,
                TimeSpan.FromSeconds(30)) ||
            IsMonotonicProbeFresh(0, stored, frequency, TimeSpan.FromSeconds(30)) ||
            IsMonotonicProbeFresh(stored, stored, 0, TimeSpan.FromSeconds(30)) ||
            IsMonotonicProbeFresh(stored, stored, frequency, TimeSpan.Zero))
            throw new InvalidOperationException("AI service probe cache monotonic TTL regressed.");
        // A long-lived RuntimeHost must not accumulate unbounded service
        // identities. Evicting only the oldest invokes a fresh safety probe.
        var bounded = new Dictionary<string, (long CollectedStamp, bool Value)>(
            StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 260; i++)
            StoreBoundedProbe(bounded, "service-" + i, i % 2 == 0, i);
        if (bounded.Count != 256 || bounded.ContainsKey("service-1") ||
            bounded.ContainsKey("service-4") || !bounded.ContainsKey("service-5") ||
            !bounded.TryGetValue("service-260", out _))
            throw new InvalidOperationException("AI service probe cache exceeded capacity or evicted a fresh entry.");
        StoreBoundedProbe(bounded, "SERVICE-260", false, 500);
        if (bounded.Count != 256 || bounded["service-260"].Value)
            throw new InvalidOperationException("AI service probe cache case-insensitive refresh failed.");
        // All three driver restore paths (manual Restore all, hold expiry,
        // device attachment) must read a fresh Type=kernel, Start=Disabled
        // and trusted path before they restore demand startup (3).
        return RunMonotonicProbeCacheSmokePhase(frequency, stored);
    }
}