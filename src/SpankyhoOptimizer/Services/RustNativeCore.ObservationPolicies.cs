using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int ObservationPoliciesAbi = 0x000D4B00;
    private static int _observationPoliciesAbi = -1;

    private static bool ObservationPoliciesAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_observationPoliciesAbi < 0)
                _observationPoliciesAbi = Version >= ObservationPoliciesAbi ? 1 : 0;
            return _observationPoliciesAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_working_set_should_refresh(long last, long now);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_working_set_sample_fresh(long measured, long snapshot);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_cache_stamp_fresh(long captured, long now, long lifetime);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_smoothness_fresh(
        long updated, byte updatedKind, long now, byte nowKind, long limit);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_temperature_reading_fresh(long updated, long now, long maxAge);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_themes_cache_can_expire(
        int callbackEpoch, int currentEpoch, byte windowClosing);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_overview_temperature_should_read(int activeTick);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_overview_temperature_valid(
        byte present, double value, out double valid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_overview_temperature_select_cpu(
        byte bridgePresent, double bridge, byte fanPresent, double fan, out double selected);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_overview_temperature_sensor_count(
        byte cpuPresent, double cpu, byte gpuPresent, double gpu,
        byte boardPresent, double board);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_overview_average_active_fan_rpm(
        [In] int[]? rpms, nuint length, out int average);

    internal static bool TryWorkingSetShouldRefresh(DateTime lastUtc, DateTime nowUtc, out bool refresh)
    {
        refresh = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_working_set_should_refresh(lastUtc.Ticks, nowUtc.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            refresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryWorkingSetSampleFresh(DateTime measuredUtc, DateTime snapshotUtc, out bool fresh)
    {
        fresh = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_working_set_sample_fresh(measuredUtc.Ticks, snapshotUtc.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            fresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryCacheStampFresh(DateTime capturedUtc, DateTime nowUtc, TimeSpan lifetime, out bool fresh)
    {
        fresh = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_cache_stamp_fresh(capturedUtc.Ticks, nowUtc.Ticks, lifetime.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            fresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TrySmoothnessFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan limit, out bool fresh)
    {
        fresh = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_smoothness_fresh(
                updatedUtc.Ticks, (byte)updatedUtc.Kind, nowUtc.Ticks, (byte)nowUtc.Kind, limit.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            fresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTemperatureReadingFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan maxAge, out bool fresh)
    {
        fresh = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_temperature_reading_fresh(updatedUtc.Ticks, nowUtc.Ticks, maxAge.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            fresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThemesCacheCanExpire(int callbackEpoch, int currentEpoch, bool windowClosing, out bool expire)
    {
        expire = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_themes_cache_can_expire(
                callbackEpoch, currentEpoch, (byte)(windowClosing ? 1 : 0));
            if (verdict is < 0 or > 1)
                return false;
            expire = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryOverviewTemperatureShouldRead(int activeTick, out bool read)
    {
        read = false;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_overview_temperature_should_read(activeTick);
            if (verdict is < 0 or > 1)
                return false;
            read = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryOverviewTemperatureValid(double? temperature, out double? valid)
    {
        valid = null;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int status = spanky_overview_temperature_valid(
                (byte)(temperature.HasValue ? 1 : 0), temperature ?? 0, out double value);
            if (status is < 0 or > 1)
                return false;
            valid = status == 1 ? value : null;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryOverviewTemperatureSelectCpu(double? bridge, double? fanAgent, out double? selected)
    {
        selected = null;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int status = spanky_overview_temperature_select_cpu(
                (byte)(bridge.HasValue ? 1 : 0), bridge ?? 0,
                (byte)(fanAgent.HasValue ? 1 : 0), fanAgent ?? 0, out double value);
            if (status is < 0 or > 1)
                return false;
            selected = status == 1 ? value : null;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryOverviewTemperatureSensorCount(double? cpu, double? gpu, double? board, out int count)
    {
        count = 0;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int verdict = spanky_overview_temperature_sensor_count(
                (byte)(cpu.HasValue ? 1 : 0), cpu ?? 0,
                (byte)(gpu.HasValue ? 1 : 0), gpu ?? 0,
                (byte)(board.HasValue ? 1 : 0), board ?? 0);
            if (verdict is < 0 or > 3)
                return false;
            count = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryOverviewAverageActiveFanRpm(int[]? rpms, out int? average)
    {
        average = null;
        if (!ObservationPoliciesAvailable)
            return false;
        try
        {
            int status = spanky_overview_average_active_fan_rpm(
                rpms, (nuint)(rpms?.Length ?? 0), out int value);
            if (status is < 0 or > 1)
                return false;
            average = status == 1 ? value : null;
            return true;
        }
        catch (EntryPointNotFoundException) { _observationPoliciesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
