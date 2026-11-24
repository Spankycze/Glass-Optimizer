using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int FanWatchdogServiceStartAbi = 0x000D4F00;
    private static int _fanWatchdogServiceStartAbi = -1;

    private static bool FanWatchdogServiceStartAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_fanWatchdogServiceStartAbi < 0)
                _fanWatchdogServiceStartAbi = Version >= FanWatchdogServiceStartAbi ? 1 : 0;
            return _fanWatchdogServiceStartAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_should_restart(byte heartbeatFresh);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_periodic_work_due(
        long lastUtc, long nowUtc, long interval);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_matches_process_start(
        long startedUtc, long heartbeatWrittenUtc);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_watchdog_heartbeat_timestamp_fresh(
        long writtenUtc, long nowUtc, long maxAge);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_service_start_normalize(int value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_service_start_retain_unknown(int liveStart);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_service_start_block_reason(
        int liveStart, byte hasExpected, int expectedStart);

    internal static bool TryFanWatchdogShouldRestart(bool heartbeatFresh, out bool restart)
    {
        restart = false;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            int verdict = spanky_fan_watchdog_should_restart((byte)(heartbeatFresh ? 1 : 0));
            if (verdict is < 0 or > 1)
                return false;
            restart = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogPeriodicWorkDue(
        DateTime lastUtc, DateTime nowUtc, TimeSpan interval, out bool due)
    {
        due = false;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            int verdict = spanky_fan_watchdog_periodic_work_due(
                lastUtc.Ticks, nowUtc.Ticks, interval.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            due = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogMatchesProcessStart(
        DateTime startedUtc, DateTime heartbeatWrittenUtc, out bool matches)
    {
        matches = false;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            int verdict = spanky_fan_watchdog_matches_process_start(
                startedUtc.Ticks, heartbeatWrittenUtc.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            matches = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryFanWatchdogHeartbeatTimestampFresh(
        DateTime writtenUtc, DateTime nowUtc, TimeSpan maxAge, out bool fresh)
    {
        fresh = false;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            int verdict = spanky_fan_watchdog_heartbeat_timestamp_fresh(
                writtenUtc.Ticks, nowUtc.Ticks, maxAge.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            fresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiServiceStartNormalize(object? raw, out int start)
    {
        start = -1;
        if (!FanWatchdogServiceStartAvailable || raw is not int value)
            return false;
        try
        {
            start = spanky_ai_service_start_normalize(value);
            return start == -1 || start is >= 0 and <= 4;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiServiceStartRetainUnknown(int liveStart, out bool retain)
    {
        retain = false;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_service_start_retain_unknown(liveStart);
            if (verdict is < 0 or > 1)
                return false;
            retain = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiServiceStartBlockReason(
        int liveStart, int? expectedOriginalStart, out int reason)
    {
        reason = 0;
        if (!FanWatchdogServiceStartAvailable)
            return false;
        try
        {
            reason = spanky_ai_service_start_block_reason(
                liveStart, (byte)(expectedOriginalStart.HasValue ? 1 : 0),
                expectedOriginalStart ?? 0);
            return reason is >= 0 and <= 2;
        }
        catch (EntryPointNotFoundException) { _fanWatchdogServiceStartAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
