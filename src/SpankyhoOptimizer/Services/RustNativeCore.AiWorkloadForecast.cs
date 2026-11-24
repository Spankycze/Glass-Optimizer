using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiWorkloadForecastAbi = 0x000D4800;
    internal const int AiWorkloadForecastBuckets = 7 * 24;

    internal sealed class AiWorkloadForecastHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public AiWorkloadForecastHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_ai_workload_forecast_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiWorkloadForecastStatistics
    {
        internal int LearnedHours;
        internal int BusyHours;
        internal int QuietHours;
        internal double AvgActivity;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern AiWorkloadForecastHandle spanky_ai_workload_forecast_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_workload_forecast_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_forecast_load(
        AiWorkloadForecastHandle handle,
        [In] double[] active, [In] double[] game, [In] int[] count,
        uint activeLength, uint gameLength, uint countLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_forecast_add(
        AiWorkloadForecastHandle handle, int bucket, byte active, byte game);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_forecast_expects_activity_soon(
        AiWorkloadForecastHandle handle, int currentBucket, int nextBucket);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_forecast_get_statistics(
        AiWorkloadForecastHandle handle, out AiWorkloadForecastStatistics statistics);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_forecast_read_state(
        AiWorkloadForecastHandle handle,
        [Out] double[] active, [Out] double[] game, [Out] int[] count,
        uint activeLength, uint gameLength, uint countLength);

    internal static AiWorkloadForecastHandle? CreateAiWorkloadForecast()
    {
        if (!IsAvailable || Version < AiWorkloadForecastAbi)
            return null;
        try
        {
            var handle = spanky_ai_workload_forecast_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return null;
        }
    }

    internal static bool LoadAiWorkloadForecast(AiWorkloadForecastHandle handle,
        double[] active, double[] game, int[] count)
    {
        if (handle.IsInvalid || !ValidAiWorkloadForecastState(active, game, count))
            return false;
        try
        {
            return spanky_ai_workload_forecast_load(handle, active, game, count,
                (uint)active.Length, (uint)game.Length, (uint)count.Length) == 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool AddAiWorkloadForecast(AiWorkloadForecastHandle handle,
        int bucket, bool active, bool game)
    {
        if (handle.IsInvalid || bucket < 0 || bucket >= AiWorkloadForecastBuckets)
            return false;
        try
        {
            return spanky_ai_workload_forecast_add(handle, bucket,
                (byte)(active ? 1 : 0), (byte)(game ? 1 : 0)) == 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiWorkloadForecastExpectsActivitySoon(
        AiWorkloadForecastHandle handle, int currentBucket, int nextBucket,
        out bool expectsActivitySoon)
    {
        expectsActivitySoon = false;
        if (handle.IsInvalid || currentBucket < 0 || currentBucket >= AiWorkloadForecastBuckets ||
            nextBucket < 0 || nextBucket >= AiWorkloadForecastBuckets)
            return false;
        try
        {
            int status = spanky_ai_workload_forecast_expects_activity_soon(
                handle, currentBucket, nextBucket);
            if (status is not (0 or 1))
                return false;
            expectsActivitySoon = status == 1;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiWorkloadForecastStatistics(
        AiWorkloadForecastHandle handle,
        out (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity) statistics)
    {
        statistics = default;
        if (handle.IsInvalid)
            return false;
        try
        {
            if (spanky_ai_workload_forecast_get_statistics(handle, out var value) != 1 ||
                value.LearnedHours < 0 || value.LearnedHours > AiWorkloadForecastBuckets ||
                value.BusyHours < 0 || value.BusyHours > AiWorkloadForecastBuckets ||
                value.QuietHours < 0 || value.QuietHours > AiWorkloadForecastBuckets ||
                value.BusyHours + value.QuietHours > value.LearnedHours ||
                !double.IsFinite(value.AvgActivity) || value.AvgActivity < 0 || value.AvgActivity > 1 ||
                (value.LearnedHours == 0 && value.AvgActivity != 0))
                return false;
            statistics = (value.LearnedHours, value.BusyHours, value.QuietHours, value.AvgActivity);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryReadAiWorkloadForecastState(AiWorkloadForecastHandle handle,
        out double[] active, out double[] game, out int[] count)
    {
        active = new double[AiWorkloadForecastBuckets];
        game = new double[AiWorkloadForecastBuckets];
        count = new int[AiWorkloadForecastBuckets];
        if (handle.IsInvalid)
            return false;
        try
        {
            return spanky_ai_workload_forecast_read_state(handle, active, game, count,
                (uint)active.Length, (uint)game.Length, (uint)count.Length) == 1 &&
                ValidAiWorkloadForecastState(active, game, count);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    private static bool ValidAiWorkloadForecastState(
        double[] active, double[] game, int[] count)
    {
        if (active is null || game is null || count is null ||
            active.Length != AiWorkloadForecastBuckets ||
            game.Length != AiWorkloadForecastBuckets ||
            count.Length != AiWorkloadForecastBuckets)
            return false;
        for (int i = 0; i < AiWorkloadForecastBuckets; i++)
        {
            if (!double.IsFinite(active[i]) || active[i] is < 0 or > 1 ||
                !double.IsFinite(game[i]) || game[i] is < 0 or > 1 || count[i] < 0)
                return false;
        }
        return true;
    }
}
