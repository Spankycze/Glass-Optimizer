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
internal sealed partial class AdaptiveCpuAccessDeniedCache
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
        var (cache, now) = RunAccessDeniedCacheSetupPhase();
        return RunAccessDeniedCacheMixedPhase(cache, now);
    }
}
