// Workload classification, flags and publication gates.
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
    private static extern int spanky_ai_classify_workload(
        byte gameActive, byte realIdle,
        [MarshalAs(UnmanagedType.LPWStr)] string? foreground,
        [MarshalAs(UnmanagedType.LPWStr)] string? topCpuProcess,
        double topCpuPercent, double totalLoadPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_flags(int workload);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_allows_measured_trial(
        int phase, byte allowBackgroundMutation, int confidence,
        byte realIdle, byte gameActive, int workload);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_sample_admissible(
        byte gameActive, byte realIdle, double loadPercent, int workload);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_published_eligible(
        int workload, int confidence, byte realIdle, byte gameActive,
        double loadPercent, double selfPressure);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trusted_overhead(
        byte healthPresent, byte enabled, long healthTicks, long nowTicks,
        double processCpuPercent, double workingSetMb, double managedMemoryMb,
        double pressureScore, int threads, int handles, int maintenanceIntervalSeconds,
        [MarshalAs(UnmanagedType.LPWStr)] string? state);
    internal static bool TryAiClassifyWorkload(
        bool gameActive, bool realIdle, string? foreground, string? topCpuProcess,
        double topCpuPercent, double totalLoadPercent, out int workload)
    {
        workload = 0;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_classify_workload(
                (byte)(gameActive ? 1 : 0), (byte)(realIdle ? 1 : 0),
                foreground, topCpuProcess, topCpuPercent, totalLoadPercent);
            if (result is < 0 or > 4) return false;
            workload = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiWorkloadFlags(int workload, out int flags)
    {
        flags = 0;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_workload_flags(workload);
            if (result is < 0 or > 7) return false;
            flags = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiAllowsMeasuredTrial(
        int phase, bool allowBackgroundMutation, int confidence,
        bool realIdle, bool gameActive, int workload, out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_allows_measured_trial(
                phase, (byte)(allowBackgroundMutation ? 1 : 0), confidence,
                (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), workload);
            if (result is < 0 or > 1) return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiQuietSampleAdmissible(
        bool gameActive, bool realIdle, double loadPercent, int workload, out bool admissible)
    {
        admissible = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_quiet_sample_admissible(
                (byte)(gameActive ? 1 : 0), (byte)(realIdle ? 1 : 0), loadPercent, workload);
            if (result is < 0 or > 1) return false;
            admissible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPublishedEligible(
        int workload, int confidence, bool realIdle, bool gameActive,
        double loadPercent, double selfPressure, out bool eligible)
    {
        eligible = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_published_eligible(
                workload, confidence, (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0),
                loadPercent, selfPressure);
            if (result is < 0 or > 1) return false;
            eligible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiTrustedOverhead(
        bool healthPresent, bool enabled, long healthTicks, long nowTicks,
        double processCpuPercent, double workingSetMb, double managedMemoryMb,
        double pressureScore, int threads, int handles, int maintenanceIntervalSeconds,
        string? state, out bool trusted)
    {
        trusted = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_trusted_overhead(
                (byte)(healthPresent ? 1 : 0), (byte)(enabled ? 1 : 0),
                healthTicks, nowTicks, processCpuPercent, workingSetMb, managedMemoryMb,
                pressureScore, threads, handles, maintenanceIntervalSeconds, state);
            if (result is < 0 or > 1) return false;
            trusted = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_blocked_classify(
        [MarshalAs(UnmanagedType.LPWStr)] string? reason);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_resolve(
        byte statusPresent, long updatedTicks, byte updatedKind, byte gameActive,
        [MarshalAs(UnmanagedType.LPWStr)] string? workload, byte statusRealIdle,
        int foregroundPid, long foregroundHwnd,
        [MarshalAs(UnmanagedType.LPWStr)] string? foregroundProcess,
        double topCpuPercent, long cpuObservedTicks, byte cpuObservedKind,
        byte realIdle, double loadPercent, long nowTicks, byte nowKind, out int workloadOut);
}
