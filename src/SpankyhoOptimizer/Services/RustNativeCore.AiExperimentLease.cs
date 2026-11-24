using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiExperimentLeaseAbi = 0x000D5200;
    private static int _aiExperimentLeaseAbi = -1;

    private static bool AiExperimentLeaseAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiExperimentLeaseAbi < 0)
                _aiExperimentLeaseAbi = Version >= AiExperimentLeaseAbi ? 1 : 0;
            return _aiExperimentLeaseAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_lease_expired_wall_clock(
        long lastTouchTicks, long nowTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_lease_expired_monotonic(
        long touchedTicks, long nowTicks, long frequency);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_lease_may_expire(uint flags);

    internal static bool TryAiWallClockLeaseExpired(
        long lastTouchTicks, long nowTicks, out bool expired)
    {
        expired = false;
        if (!AiExperimentLeaseAvailable)
            return false;
        try
        {
            int result = spanky_ai_lease_expired_wall_clock(lastTouchTicks, nowTicks);
            if (result is < 0 or > 1)
                return false;
            expired = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiExperimentLeaseAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiMonotonicLeaseExpired(
        long touchedTicks, long nowTicks, long frequency, out bool expired)
    {
        expired = false;
        if (!AiExperimentLeaseAvailable)
            return false;
        try
        {
            int result = spanky_ai_lease_expired_monotonic(touchedTicks, nowTicks, frequency);
            if (result is < 0 or > 1)
                return false;
            expired = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiExperimentLeaseAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiMayExpireLocalLease(uint flags, out bool mayExpire)
    {
        mayExpire = false;
        if (!AiExperimentLeaseAvailable)
            return false;
        try
        {
            int result = spanky_ai_lease_may_expire(flags);
            if (result is < 0 or > 1)
                return false;
            mayExpire = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiExperimentLeaseAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
