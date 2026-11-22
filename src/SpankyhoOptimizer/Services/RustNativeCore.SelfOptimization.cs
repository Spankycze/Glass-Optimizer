using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_self_pressure_score(double cpu, double workingSet,
        int threads, int handles, double ramGrowth, double handleGrowth);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_requires_ewma_reset(double cpu, double workingSet,
        double ramGrowth, double handleGrowth);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_is_pressured(double pressure, double managedMemory,
        double ramGrowth, double handleGrowth);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_is_calm(double pressure, double managedMemory,
        double ramGrowth, double handleGrowth);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_sampling_interval_ms(int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_requires_fresh_baseline(long lastSampleTicks,
        long nowTicks, byte previouslyEnabledTrue);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_try_monotonic_elapsed_ms(long previousTicks,
        long currentTicks, long frequency, out double elapsedMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_requires_monotonic_baseline(long previousTicks,
        long currentTicks, long frequency, byte previouslyEnabledTrue);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_try_process_cpu_percent(long previousCpuTicks,
        long currentCpuTicks, double elapsedMs, int logicalProcessors, out double percent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_self_blend_ewma(double previous, double observed,
        double previousWeight, byte initialized);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_apply_workload_floor(int intervalSeconds, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_self_state(double pressure, int intervalSeconds,
        double ramGrowth, double handleGrowth);

    // All entry points share RuntimePolicyAbi (0x000D1300). Unavailable native
    // evidence is fail-closed, never a managed implementation of the policy.
    internal static double SelfPressureScore(double cpu, double workingSet, int threads,
        int handles, double ramGrowth, double handleGrowth)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return 10d;
        try { return spanky_ai_self_pressure_score(cpu, workingSet, threads, handles, ramGrowth, handleGrowth); }
        catch (EntryPointNotFoundException) { _available = false; return 10d; }
        catch (DllNotFoundException) { _available = false; return 10d; }
        catch (BadImageFormatException) { _available = false; return 10d; }
    }

    internal static bool SelfRequiresEwmaReset(double cpu, double workingSet,
        double ramGrowth, double handleGrowth)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_self_requires_ewma_reset(cpu, workingSet, ramGrowth, handleGrowth) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool SelfIsPressured(double pressure, double managedMemory,
        double ramGrowth, double handleGrowth)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_self_is_pressured(pressure, managedMemory, ramGrowth, handleGrowth) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool SelfIsCalm(double pressure, double managedMemory,
        double ramGrowth, double handleGrowth)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_self_is_calm(pressure, managedMemory, ramGrowth, handleGrowth) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static int SelfSamplingIntervalMilliseconds(AiWorkloadClass workload)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return 60_000;
        try { return spanky_ai_self_sampling_interval_ms((int)workload); }
        catch (EntryPointNotFoundException) { _available = false; return 60_000; }
        catch (DllNotFoundException) { _available = false; return 60_000; }
        catch (BadImageFormatException) { _available = false; return 60_000; }
    }

    internal static bool SelfRequiresFreshBaseline(DateTime lastSampleUtc, DateTime nowUtc,
        bool? previouslyEnabled)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_self_requires_fresh_baseline(lastSampleUtc.Ticks, nowUtc.Ticks,
            (byte)(previouslyEnabled == true ? 1 : 0)) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool SelfTryMonotonicElapsedMilliseconds(long previousTicks,
        long currentTicks, long frequency, out double elapsedMs)
    {
        elapsedMs = 0;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_self_try_monotonic_elapsed_ms(previousTicks, currentTicks, frequency, out elapsedMs) == 1; }
        catch (EntryPointNotFoundException) { _available = false; elapsedMs = 0; return false; }
        catch (DllNotFoundException) { _available = false; elapsedMs = 0; return false; }
        catch (BadImageFormatException) { _available = false; elapsedMs = 0; return false; }
    }

    internal static bool SelfRequiresMonotonicBaseline(long previousTicks,
        long currentTicks, long frequency, bool? previouslyEnabled)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_self_requires_monotonic_baseline(previousTicks, currentTicks, frequency,
            (byte)(previouslyEnabled == true ? 1 : 0)) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool SelfTryProcessCpuPercent(TimeSpan previousCpu, TimeSpan currentCpu,
        double elapsedMs, int logicalProcessors, out double percent)
    {
        percent = 0;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_self_try_process_cpu_percent(previousCpu.Ticks, currentCpu.Ticks,
            elapsedMs, logicalProcessors, out percent) == 1; }
        catch (EntryPointNotFoundException) { _available = false; percent = 0; return false; }
        catch (DllNotFoundException) { _available = false; percent = 0; return false; }
        catch (BadImageFormatException) { _available = false; percent = 0; return false; }
    }

    internal static double SelfBlendEwma(double previous, double observed,
        double previousWeight, bool initialized)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return double.NaN;
        try { return spanky_ai_self_blend_ewma(previous, observed, previousWeight, (byte)(initialized ? 1 : 0)); }
        catch (EntryPointNotFoundException) { _available = false; return double.NaN; }
        catch (DllNotFoundException) { _available = false; return double.NaN; }
        catch (BadImageFormatException) { _available = false; return double.NaN; }
    }

    internal static int SelfApplyWorkloadFloor(int intervalSeconds, AiWorkloadClass workload)
    {
        // No finite fallback interval can safely replace this policy for every
        // input (including undefined enums). Refuse the decision without native.
        RequireRuntimePolicy();
        try { return spanky_ai_self_apply_workload_floor(intervalSeconds, (int)workload); }
        catch (EntryPointNotFoundException) { _available = false; throw; }
        catch (DllNotFoundException) { _available = false; throw; }
        catch (BadImageFormatException) { _available = false; throw; }
    }

    internal static int SelfState(double pressure, int intervalSeconds,
        double ramGrowth, double handleGrowth)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return 0;
        try { return spanky_ai_self_state(pressure, intervalSeconds, ramGrowth, handleGrowth); }
        catch (EntryPointNotFoundException) { _available = false; return 0; }
        catch (DllNotFoundException) { _available = false; return 0; }
        catch (BadImageFormatException) { _available = false; return 0; }
    }
}
