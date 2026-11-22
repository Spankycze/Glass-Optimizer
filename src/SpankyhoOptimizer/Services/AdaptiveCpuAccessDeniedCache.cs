using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Negative cache ONLY for native Win32 ERROR_ACCESS_DENIED (5) while reading
/// per-process CPU time. A failed query yielded NO CPU reading already; skipping
/// at most the next 3 snapshots avoids repeating the same exception/native
/// OpenProcess attempts. Never suppress the current foreground PID. There are no
/// name exemptions: a read that already failed yields no CPU data, and the native
/// process name stays available to every caller.
/// All cycle, expiry, eviction, activation and name decisions live in
/// NativeCore; this class only owns the handle and marshals the calls.
/// </summary>
internal sealed class AdaptiveCpuAccessDeniedCache
{
    // Mirrors the NativeCore contract asserted behaviourally below.
    private const int RecheckEveryCycles = 4;
    private const int MaximumEntries = 256;
    private const int MinimumDeniedEntriesForSkipping = 8;

    private readonly RustNativeCore.CpuDeniedCacheHandle? _native =
        RustNativeCore.CreateAiCpuDeniedCache();

    internal int SuppressedThisCycle =>
        RustNativeCore.TryGetAiCpuDeniedCounters(_native, out int suppressed, out _, out _)
            ? suppressed : 0;

    internal int AccessDeniedThisCycle =>
        RustNativeCore.TryGetAiCpuDeniedCounters(_native, out _, out int denied, out _)
            ? denied : 0;

    internal int EntryCount =>
        RustNativeCore.TryGetAiCpuDeniedCounters(_native, out _, out _, out int entries)
            ? entries : 0;

    internal void BeginCycle(DateTime nowUtc) =>
        RustNativeCore.TryBeginAiCpuDeniedCycle(_native, nowUtc);

    internal bool ShouldSkip(int pid, string processName, int foregroundPid)
    {
        // Elevated Optimizer can have just one denied system process while a
        // low-privilege monitoring context has hundreds. The name is marshalled
        // only for a PID NativeCore has already found in the denied set.
        if (!RustNativeCore.TryProbeAiCpuDeniedSkip(
                _native, pid, foregroundPid, out int state))
            return false;
        return state == RustNativeCore.CpuDeniedSkipNeedsName &&
            RustNativeCore.TryConfirmAiCpuDeniedSkip(_native, pid, processName);
    }

    internal void RecordDenied(int pid, string name, int foregroundPid) =>
        RustNativeCore.TryRecordAiCpuDenied(_native, pid, name, foregroundPid);

    private static void RequireNative(RustNativeCore.CpuDeniedCacheHandle? handle)
    {
        if (!RustNativeCore.TryGetAiCpuDeniedCounters(handle, out _, out _, out _))
            throw new InvalidOperationException(
                "Native CPU access-denied cache is unavailable; suppression cannot be verified.");
    }

    internal static string RunFunctionalSmoke()
    {
        var cache = new AdaptiveCpuAccessDeniedCache();
        RequireNative(cache._native);
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var few = new AdaptiveCpuAccessDeniedCache();
        few.BeginCycle(now);
        few.RecordDenied(6000, "DeniedBackground", 100);
        if (few.ShouldSkip(6000, "DeniedBackground", 100))
            throw new InvalidOperationException(
                "Few permission denials should not activate native CPU cache.");
        cache.BeginCycle(now);
        for (int i = 0; i < MinimumDeniedEntriesForSkipping - 1; i++)
            cache.RecordDenied(9000 + i, "DeniedBackground", 100);
        cache.RecordDenied(6000, "DeniedBackground", 100);
        if (!cache.ShouldSkip(6000, "DeniedBackground", 100) ||
            cache.ShouldSkip(6000, "DifferentProcess", 100) ||
            cache.ShouldSkip(6000, "DeniedBackground", 100))
            throw new InvalidOperationException("PID name-change negative cache invalidation failed.");
        cache.RecordDenied(6000, "DeniedBackground", 100);
        for (int i = 0; i < 3; i++)
        {
            cache.BeginCycle(now.AddSeconds(2 * (i + 1)));
            if (!cache.ShouldSkip(6000, "DeniedBackground", 100))
                throw new InvalidOperationException("Denied PID cache expired too early.");
        }
        cache.BeginCycle(now.AddSeconds(8));
        if (cache.ShouldSkip(6000, "DeniedBackground", 100))
            throw new InvalidOperationException("Denied PID retry was delayed too long.");
        cache.RecordDenied(7000, "AnotherProcess", 100);
        if (cache.ShouldSkip(7000, "AnotherProcess", 7000))
            throw new InvalidOperationException("Foreground CPU should never be skipped.");
        cache.RecordDenied(7100, "SleepyProcess", 100);
        cache.BeginCycle(now.AddHours(1));
        if (cache.ShouldSkip(7100, "SleepyProcess", 100))
            throw new InvalidOperationException("Sleep made negative CPU cache stale.");
        cache.RecordDenied(7100, "SleepyProcess", 100);
        cache.BeginCycle(now.AddSeconds(-1));
        if (cache.EntryCount != 0 ||
            cache.ShouldSkip(7100, "SleepyProcess", 100))
            throw new InvalidOperationException("Backward clock jump retained stale denial.");
        for (int i = 0; i < 1000; i++)
            cache.RecordDenied(i + 10000, "DeniedBackground", 100);
        if (cache.EntryCount > MaximumEntries)
            throw new InvalidOperationException("Negative CPU cache grew unbounded.");
        var fullCache = new AdaptiveCpuAccessDeniedCache();
        RequireNative(fullCache._native);
        fullCache.BeginCycle(now);
        for (int i = 0; i < MaximumEntries; i++)
            fullCache.RecordDenied(20000 + i, "DeniedBackground", 100);
        fullCache.RecordDenied(30000, "DeniedBackground", 100);
        if (!fullCache.ShouldSkip(20255, "DeniedBackground", 100) ||
            !fullCache.ShouldSkip(30000, "DeniedBackground", 100) ||
            fullCache.EntryCount != MaximumEntries)
            throw new InvalidOperationException("Cache capacity eviction removed fresh entries.");
        // Saturation with an expired generation should reclaim stale entries
        // instead of evicting the recently refreshed live PID.
        var mixedCache = new AdaptiveCpuAccessDeniedCache();
        RequireNative(mixedCache._native);
        mixedCache.BeginCycle(now);
        for (int i = 0; i < MaximumEntries; i++)
            mixedCache.RecordDenied(40000 + i, "DeniedBackground", 100);
        mixedCache.BeginCycle(now.AddSeconds(6));
        for (int i = 40; i < 48; i++)
            mixedCache.RecordDenied(40000 + i, "DeniedBackground", 100);
        mixedCache.BeginCycle(now.AddSeconds(8));
        mixedCache.RecordDenied(50000, "DeniedBackground", 100);
        if (!mixedCache.ShouldSkip(40042, "DeniedBackground", 100) ||
            mixedCache.EntryCount != 9 ||
            mixedCache.ShouldSkip(40049, "DeniedBackground", 100))
            throw new InvalidOperationException("Expired entries displaced live denial.");
        cache.BeginCycle(now.AddHours(1));
        if (cache.SuppressedThisCycle != 0 || cache.AccessDeniedThisCycle != 0)
            throw new InvalidOperationException("Counters not reset between CPU snapshots.");

        const int probes = 32768;
        cache.RecordDenied(12345, "DeniedBackground", 100);
        // With the >=8 distinct-denial activation policy, a single denied PID
        // after cache expiry must not suppress native CPU reads.
        if (cache.ShouldSkip(12345, "DeniedBackground", 100))
            throw new InvalidOperationException("Single denial activated CPU suppression.");
        for (int i = 0; i < 7; i++)
            cache.RecordDenied(60000 + i, "DeniedBackground", 100);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < probes; i++)
            if (!cache.ShouldSkip(12345, "DeniedBackground", 100))
                throw new InvalidOperationException("Negative CPU cache lost stable PID.");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (bytes > 128)
            throw new InvalidOperationException("Access denied CPU hot path allocated memory.");
        return $"ADAPTIVE_CPU_ACCESS_DENIED_CACHE_SMOKE_OK protectedForeground=true " +
            $"nameExemptions=none nameChangeRetry=true " +
            $"retryEveryCycles={RecheckEveryCycles} boundedEntries={MaximumEntries} " +
            $"minDeniedActivation={MinimumDeniedEntriesForSkipping} " +
            "lowDenialCostAvoided=true suspendAndClockRollbackRetry=true " +
            $"hotChecks={probes} hotMs={ms:0.###} hotAllocB={bytes} writes=0 nativeOwned=true";
    }
}
