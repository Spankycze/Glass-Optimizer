// Active power scheme reads, writes and duplication.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_fresh(byte present, long updated, byte updatedKind,
        long now, byte nowKind, long maximumAge);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_write_due(byte changed, long last, long now);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_reuse(byte known, byte mutated,
        [MarshalAs(UnmanagedType.LPWStr)] string? status, uint statusLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? preflight, uint preflightLength);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_choose_mode([In] ref PowerModeInput input, ref PowerModeState state);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_mode_values(int mode);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_ownership_original(byte managed, int applied, int original, int current, byte autonomousEpp);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_observed_mode_commit(byte changed, byte confirmed, byte samePlan);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_mutation_due(byte eppKnown, int currentEpp, int desiredEpp, byte eppEnabled,
        byte boostKnown, int currentBoost, int desiredBoost, byte boostSuppressed);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_refresh_due(long previous, long now, long frequency, long intervalTicks);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_wall_clock_due(long now, long previous, long intervalTicks, byte force);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_active_power_scheme(out Guid guid);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_active_power_scheme_name_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_set_active_power_scheme(ref Guid guid);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_ac_power_value_index(
        ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_write_ac_power_value_index(
        ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_duplicate_power_scheme(ref Guid source, out Guid created);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_delete_power_scheme(ref Guid guid);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_usb_hid_power_counts(out uint total, out uint enabled);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_power_alias_rows_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_format_power_value_utf8(
        string id, int value, int hasValue, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_clean_powershell_message_utf8(
        string text, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_power_scheme_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_resolve_powershell_modules_utf8(
        nint names, int nameUnits, int nameCount, nint roots, int rootUnits, int rootCount,
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_system_power_status(out byte batteryFlag);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_power(double watts);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_clock(double mhz);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_confidence(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_anomaly(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_predicted_temperature(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_cpu_temperature(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_has_performance_demand(
        byte gameActive, double loadPercent, double packagePowerW, double clockMhz,
        double anomalyScore, int workload, double confidence);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_should_thermal_guard(
        byte gameActive, double predictedTemp10s, double loadPercent, double confidence);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_fallback_interactive_vote_gain(int workload, double cpuLoadPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_performance_vote_gain(
        byte performanceSignal, int workload, double confidence, double loadPercent, double packagePowerW);
    internal static bool TryAiPowerUsablePower(double? watts, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_power(watts ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerUsableClock(double? mhz, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_clock(mhz ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerUsableConfidence(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_confidence(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerUsableAnomaly(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_anomaly(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerUsablePredictedTemperature(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_predicted_temperature(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerUsableCpuTemperature(double? value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_cpu_temperature(value ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerHasPerformanceDemand(
        bool gameActive, double loadPercent, double? packagePowerW, double? clockMHz,
        double anomalyScore, AiWorkloadClass workload, double confidence, out bool demand)
    {
        demand = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            demand = spanky_ai_power_has_performance_demand(
                (byte)(gameActive ? 1 : 0), loadPercent, packagePowerW ?? double.NaN,
                clockMHz ?? double.NaN, anomalyScore, (int)workload, confidence) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerShouldThermalGuard(
        bool gameActive, double predictedTemp10s, double loadPercent, double confidence, out bool guard)
    {
        guard = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            guard = spanky_ai_power_should_thermal_guard(
                (byte)(gameActive ? 1 : 0), predictedTemp10s, loadPercent, confidence) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerFallbackInteractiveVoteGain(
        AiWorkloadClass workload, double cpuLoadPercent, out int gain)
    {
        gain = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            gain = spanky_ai_power_fallback_interactive_vote_gain((int)workload, cpuLoadPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPowerPerformanceVoteGain(
        bool performanceSignal, AiWorkloadClass workload, double confidence,
        double loadPercent, double? packagePowerW, out int gain)
    {
        gain = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            gain = spanky_ai_power_performance_vote_gain(
                (byte)(performanceSignal ? 1 : 0), (int)workload, confidence,
                loadPercent, packagePowerW ?? double.NaN);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
