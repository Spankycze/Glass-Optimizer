using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiAdaptiveProcessScanAbi = 0x000D4E00;
    private static int _aiAdaptiveProcessScanAbi = -1;

    private static bool AiAdaptiveProcessScanAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiAdaptiveProcessScanAbi < 0)
                _aiAdaptiveProcessScanAbi = Version >= AiAdaptiveProcessScanAbi ? 1 : 0;
            return _aiAdaptiveProcessScanAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scan_interval_seconds(
        int workload, byte gameActive, byte hasCpuPercent, double cpuPercent,
        byte userActuallyAway);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_scan_cpu_window_seconds(
        long previousTimestamp, long currentTimestamp, long frequency);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scan_cpu_window_comparable(
        long previousTimestamp, long currentTimestamp, long frequency);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scan_same_foreground(
        nint beforeHandle, int beforeProcessId, nint afterHandle, int afterProcessId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scan_can_reuse(
        long lastSampleTicks, long nowTicks, long intervalTicks,
        int previousForegroundPid, int currentForegroundPid, byte hasWindow,
        nint previousWindowHandle, nint currentWindowHandle);

    internal static bool TryAiAdaptiveScanInterval(
        AiWorkloadClass workload, bool gameActive, double? liveCpuPercent,
        bool userActuallyAway, out TimeSpan interval)
    {
        interval = default;
        if (!AiAdaptiveProcessScanAvailable)
            return false;
        try
        {
            int seconds = spanky_ai_scan_interval_seconds(
                (int)workload, (byte)(gameActive ? 1 : 0),
                (byte)(liveCpuPercent.HasValue ? 1 : 0), liveCpuPercent ?? 0d,
                (byte)(userActuallyAway ? 1 : 0));
            if (seconds is not (2 or 3 or 4 or 5 or 15))
                return false;
            interval = TimeSpan.FromSeconds(seconds);
            return true;
        }
        catch (EntryPointNotFoundException) { _aiAdaptiveProcessScanAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiAdaptiveScanCpuWindowSeconds(
        long previousTimestamp, long currentTimestamp, long frequency, out double seconds)
    {
        seconds = 0.25;
        if (!AiAdaptiveProcessScanAvailable)
            return false;
        try
        {
            seconds = spanky_ai_scan_cpu_window_seconds(
                previousTimestamp, currentTimestamp, frequency);
            return !double.IsNaN(seconds);
        }
        catch (EntryPointNotFoundException) { _aiAdaptiveProcessScanAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiAdaptiveScanCpuWindowComparable(
        long previousTimestamp, long currentTimestamp, long frequency, out bool comparable)
    {
        comparable = false;
        if (!AiAdaptiveProcessScanAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_scan_cpu_window_comparable(
                previousTimestamp, currentTimestamp, frequency);
            if (verdict is < 0 or > 1)
                return false;
            comparable = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiAdaptiveProcessScanAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiAdaptiveScanSameForeground(
        nint beforeHandle, int beforeProcessId, nint afterHandle, int afterProcessId,
        out bool same)
    {
        same = false;
        if (!AiAdaptiveProcessScanAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_scan_same_foreground(
                beforeHandle, beforeProcessId, afterHandle, afterProcessId);
            if (verdict is < 0 or > 1)
                return false;
            same = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiAdaptiveProcessScanAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiAdaptiveScanCanReuse(
        DateTime lastSampleUtc, DateTime nowUtc, TimeSpan interval,
        int previousForegroundPid, int currentForegroundPid, bool hasWindow,
        nint previousWindowHandle, nint currentWindowHandle, out bool reuse)
    {
        reuse = false;
        if (!AiAdaptiveProcessScanAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_scan_can_reuse(
                lastSampleUtc.Ticks, nowUtc.Ticks, interval.Ticks,
                previousForegroundPid, currentForegroundPid, (byte)(hasWindow ? 1 : 0),
                previousWindowHandle, currentWindowHandle);
            if (verdict is < 0 or > 1)
                return false;
            reuse = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiAdaptiveProcessScanAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
