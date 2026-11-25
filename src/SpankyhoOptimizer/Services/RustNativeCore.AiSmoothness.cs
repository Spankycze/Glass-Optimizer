using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiSmoothnessAbi = 0x000D5D00;
    private static int _aiSmoothnessAbi = -1;

    private static bool AiSmoothnessAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiSmoothnessAbi < 0)
                _aiSmoothnessAbi = Version >= AiSmoothnessAbi ? 1 : 0;
            return _aiSmoothnessAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smoothness_evaluate(
        double usedRamPercent, double freeGib, double cpu, byte game,
        byte diskBusyPresent, double diskBusy, int sustainedDiskBusySamples,
        byte diskLatencyPresent, double diskLatencyMs, int sustainedDiskLatencySamples,
        int sustainedLogicalCoreSamples);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smoothness_disk_latency_pressure(
        byte game, byte busyPresent, double busy,
        byte latencyPresent, double latencyMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smoothness_sample_gap_reset_required(long gapTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smoothness_recovery_allows_experiment(
        int quietSamples, long lastPressureTicks, long nowTicks, long cooldownTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smoothness_recovery_remaining_seconds(
        int quietSamples, long lastPressureTicks, long nowTicks, long cooldownTicks);

    internal static bool TryAiSmoothnessEvaluate(
        double usedRamPercent, double freeGib, double cpu, bool game,
        double? diskBusy, int sustainedDiskBusySamples,
        double? diskLatencyMs, int sustainedDiskLatencySamples,
        int sustainedLogicalCoreSamples, out int state)
    {
        state = -1;
        if (!AiSmoothnessAvailable)
            return false;
        try
        {
            state = spanky_ai_smoothness_evaluate(
                usedRamPercent, freeGib, cpu, (byte)(game ? 1 : 0),
                (byte)(diskBusy.HasValue ? 1 : 0), diskBusy ?? 0,
                sustainedDiskBusySamples,
                (byte)(diskLatencyMs.HasValue ? 1 : 0), diskLatencyMs ?? 0,
                sustainedDiskLatencySamples, sustainedLogicalCoreSamples);
            return state is >= 0 and <= 7;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSmoothnessAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiSmoothnessDiskLatencyPressure(
        double? busy, double? latencyMs, bool game, out bool pressure)
    {
        pressure = false;
        if (!AiSmoothnessAvailable)
            return false;
        try
        {
            int result = spanky_ai_smoothness_disk_latency_pressure(
                (byte)(game ? 1 : 0),
                (byte)(busy.HasValue ? 1 : 0), busy ?? 0,
                (byte)(latencyMs.HasValue ? 1 : 0), latencyMs ?? 0);
            if (result is < 0 or > 1)
                return false;
            pressure = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSmoothnessAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiSmoothnessSampleGapResetRequired(
        TimeSpan gap, out bool resetRequired)
    {
        resetRequired = false;
        if (!AiSmoothnessAvailable)
            return false;
        try
        {
            int result = spanky_ai_smoothness_sample_gap_reset_required(gap.Ticks);
            if (result is < 0 or > 1)
                return false;
            resetRequired = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSmoothnessAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiSmoothnessRecoveryAllowsExperiment(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown,
        out bool allowed)
    {
        allowed = false;
        if (!AiSmoothnessAvailable)
            return false;
        try
        {
            int result = spanky_ai_smoothness_recovery_allows_experiment(
                quietSamples, lastPressure.Ticks, now.Ticks, cooldown.Ticks);
            if (result is < 0 or > 1)
                return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSmoothnessAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiSmoothnessRecoveryRemainingSeconds(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown,
        out int seconds)
    {
        seconds = 0;
        if (!AiSmoothnessAvailable)
            return false;
        try
        {
            int result = spanky_ai_smoothness_recovery_remaining_seconds(
                quietSamples, lastPressure.Ticks, now.Ticks, cooldown.Ticks);
            if (result < 0)
                return false;
            seconds = result;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiSmoothnessAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }
}
