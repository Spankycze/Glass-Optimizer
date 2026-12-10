using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryFanProfileShouldApplyRpm(
        int lastAppliedRpm,
        int targetRpm,
        DateTime lastApplyUtc,
        DateTime nowUtc,
        TimeSpan staleInterval,
        out bool shouldApply)
    {
        shouldApply = false;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_profile_should_apply_rpm(
                lastAppliedRpm,
                targetRpm,
                lastApplyUtc.Ticks,
                nowUtc.Ticks,
                staleInterval.Ticks);
            if (rc is < 0 or > 1)
                return false;
            shouldApply = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanProfileEvaluateUnderTargetSelfHeal(
        double averageReadback,
        int targetModeRpm,
        int prevVotes,
        out int nextVotes,
        out bool shouldHeal)
    {
        nextVotes = prevVotes;
        shouldHeal = false;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_profile_evaluate_under_target_self_heal(
                averageReadback,
                targetModeRpm,
                prevVotes,
                out nextVotes);
            if (rc is < 0 or > 1)
                return false;
            shouldHeal = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanProfileRoundTooltipRpm(double smoothedRpm, out int roundedRpm)
    {
        roundedRpm = 0;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            return spanky_fan_profile_round_tooltip_rpm(smoothedRpm, out roundedRpm) == 1;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanProfileComputeLoopDelayMs(
        double? tempC,
        bool dynamicFanControl,
        bool gameActive,
        bool isIdleMode,
        out int delayMs)
    {
        delayMs = 0;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_profile_compute_loop_delay_ms(
                (byte)(tempC.HasValue ? 1 : 0),
                tempC ?? 0,
                (byte)(dynamicFanControl ? 1 : 0),
                (byte)(gameActive ? 1 : 0),
                (byte)(isIdleMode ? 1 : 0));
            if (rc <= 0)
                return false;
            delayMs = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogParseHeartbeatBytes(
        ReadOnlySpan<byte> bytes,
        out bool valid,
        out int pid,
        out DateTime reportedUtc)
    {
        return TryFanWatchdogParseHeartbeatBytesPhase(bytes, out valid, out pid, out reportedUtc);
    }

    internal static bool TryFanWatchdogIsHeartbeatEvidenceFresh(
        DateTime fileWriteUtc,
        DateTime reportedUtc,
        DateTime nowUtc,
        TimeSpan maxAge,
        out bool fresh)
    {
        fresh = false;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_watchdog_is_heartbeat_evidence_fresh(
                fileWriteUtc.Ticks,
                reportedUtc.Ticks,
                nowUtc.Ticks,
                maxAge.Ticks);
            if (rc is < 0 or > 1)
                return false;
            fresh = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogIsAllowedAgentProcessName(string? processName, out bool allowed)
    {
        allowed = false;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_watchdog_is_allowed_agent_process_name(processName);
            if (rc is < 0 or > 1)
                return false;
            allowed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogSanitizeHealthTelemetry(
        double? tempC,
        double loadPercent,
        out double? validTemp,
        out double roundedLoad)
    {
        validTemp = null;
        roundedLoad = -1;
        if (!FanProfileRulesAvailable)
            return false;
        try
        {
            int rc = spanky_fan_watchdog_sanitize_health_telemetry(
                (byte)(tempC.HasValue ? 1 : 0),
                tempC ?? 0,
                loadPercent,
                out byte tempValidByte,
                out double sanitizedTemp,
                out roundedLoad);
            if (rc != 1)
                return false;
            validTemp = tempValidByte != 0 ? sanitizedTemp : null;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
