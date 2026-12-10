using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint FanProfileRulesAbi = 0x000D8D00;
    private static int _fanProfileRulesAbi = -1;

    private static bool FanProfileRulesAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_fanProfileRulesAbi < 0)
                _fanProfileRulesAbi = Version >= FanProfileRulesAbi ? 1 : 0;
            return _fanProfileRulesAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_clamp_initial_rpms(
        int targetRpm,
        int maxRpm,
        out int targetModeRpm,
        out int auto65BaseRpm);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_step_rpm_channel(
        int liveRpm,
        double prevSmoothed,
        byte prevSeenActive,
        int prevZeroVotes,
        out double smoothed,
        out byte seenActive,
        out int zeroVotes,
        out byte fault);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_filter_temperature(
        double rawTemp,
        byte hasFiltered,
        double prevFiltered,
        byte hasPrevFiltered,
        double prevForTrend,
        out double filtered,
        out double trend);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_should_apply_rpm(
        int lastAppliedRpm,
        int targetRpm,
        long lastApplyUtcTicks,
        long nowUtcTicks,
        long staleIntervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_evaluate_under_target_self_heal(
        double averageReadback,
        int targetModeRpm,
        int prevVotes,
        out int nextVotes);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_round_tooltip_rpm(
        double smoothedRpm,
        out int roundedRpm);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_profile_compute_loop_delay_ms(
        byte hasTemp,
        double tempC,
        byte dynamicFanControl,
        byte gameActive,
        byte isIdleMode);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_parse_heartbeat_bytes(
        ref byte bytes,
        nuint len,
        out int pid,
        out long reportedUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_is_heartbeat_evidence_fresh(
        long fileWriteUtcTicks,
        long reportedUtcTicks,
        long nowUtcTicks,
        long maxAgeTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_fan_watchdog_is_allowed_agent_process_name(
        [MarshalAs(UnmanagedType.LPWStr)] string? name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_sanitize_health_telemetry(
        byte hasTemp,
        double tempC,
        double loadPercent,
        out byte tempValid,
        out double validTemp,
        out double roundedLoad);

    internal static bool TryFanProfileClampInitialRpms(
        int targetRpm,
        int maxRpm,
        out int targetModeRpm,
        out int auto65BaseRpm)
    {
        targetModeRpm = 0;
        auto65BaseRpm = 0;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            return spanky_fan_profile_clamp_initial_rpms(
                targetRpm, maxRpm, out targetModeRpm, out auto65BaseRpm) == 1;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanProfileStepRpmChannel(
        int liveRpm,
        double prevSmoothed,
        bool prevSeenActive,
        int prevZeroVotes,
        out double smoothed,
        out bool seenActive,
        out int zeroVotes,
        out bool fault)
    {
        smoothed = prevSmoothed;
        seenActive = prevSeenActive;
        zeroVotes = prevZeroVotes;
        fault = false;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_profile_step_rpm_channel(
                liveRpm,
                prevSmoothed,
                (byte)(prevSeenActive ? 1 : 0),
                prevZeroVotes,
                out smoothed,
                out byte activeByte,
                out zeroVotes,
                out byte faultByte);
            if (rc != 1)
                return false;
            seenActive = activeByte != 0;
            fault = faultByte != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanProfileFilterTemperature(
        double rawTemp,
        double? prevFiltered,
        double? prevForTrend,
        out bool valid,
        out double filtered,
        out double trend)
    {
        valid = false;
        filtered = 0;
        trend = 0;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_profile_filter_temperature(
                rawTemp,
                (byte)(prevFiltered.HasValue ? 1 : 0),
                prevFiltered ?? 0,
                (byte)(prevForTrend.HasValue ? 1 : 0),
                prevForTrend ?? 0,
                out filtered,
                out trend);
            if (rc is < 0 or > 1)
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }


}
