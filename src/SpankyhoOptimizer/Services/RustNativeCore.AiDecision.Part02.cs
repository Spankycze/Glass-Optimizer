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
    internal static bool TryAiCpuLoadSmooth(
        double previousLoad, double rawLoad, bool previouslyInitialized,
        AiCpuLoadSource previousSource, AiCpuLoadSource currentSource, out double smoothed)
    {
        smoothed = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            smoothed = spanky_ai_cpu_load_smooth(
                previousLoad, rawLoad, (byte)(previouslyInitialized ? 1 : 0),
                (byte)previousSource, (byte)currentSource);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCpuLoadIsValid(double value, out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            valid = spanky_ai_cpu_load_is_valid(value) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_managed_task_requires_restore(
        [MarshalAs(UnmanagedType.LPWStr)] string kind, byte managed, byte sleeping,
        byte originalTaskEnabledTrue, byte taskEnabled, byte taskRunning);

    internal static bool TryAiManagedTaskRequiresRestore(
        string kind, bool managed, bool sleeping, bool originalTaskEnabledTrue,
        bool taskEnabled, bool taskRunning, out bool restore)
    {
        restore = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            restore = spanky_ai_managed_task_requires_restore(
                kind, (byte)(managed ? 1 : 0), (byte)(sleeping ? 1 : 0),
                (byte)(originalTaskEnabledTrue ? 1 : 0), (byte)(taskEnabled ? 1 : 0),
                (byte)(taskRunning ? 1 : 0)) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_logical_core_next_streak(int previous, double peakPercent, double overallCpuPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_logical_core_is_sustained(int streak);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_discovery_interval_ticks(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, double lastScanMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_quiet_epoch_start(
        byte prevPresent, long prevTicks, byte prevKind,
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long nowTicks, byte nowKind, out long outTicks, out byte outKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ordered_indices(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string?[] ids,
        uint count, int rotationCursor, [In] AiItemEvidence[] evidence,
        long nowTicks, byte nowKind, [Out] int[] outOrder);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_index_at(int cursor, int offset, int count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_cursor(int cursor, int count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_failure_count(int current);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_retry_cooldown_ticks(int failureCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_rollbacks_after_restore(int previous, byte externallyNeeded);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_restore_cooldown_ticks(int rollbackCount, byte externallyNeeded);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_should_defer_for_cooldown(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_is_measured_no_benefit(
        byte ready, byte accepted, [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_after_restore_evidence(
        byte externallyNeeded, double abs, double percent,
        byte ramPresent, double ram, byte proofPresent, long proofTicks, byte proofKind,
        out double outAbs, out double outPercent, out byte outRamPresent, out double outRam,
        out byte outProofPresent, out long outProofTicks, out byte outProofKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_requires_manual_recovery(
        [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_counts_as_blocked([In] ref AiItemEvidence evidence);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_blocked_count(
        [In] AiItemEvidence[] evidence, uint count,
        out int protectedItems, out int unavailable, out int other,
        out int observed, out int recentlyUsed, out int candidates, out int unreadable);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_last_confirmed_use(
        byte priorPresent, long priorTicks, byte priorKind, int currentUsage,
        long nowTicks, byte nowKind, out byte outPresent, out long outTicks, out byte outKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_effective_usage(
        int currentUsage, byte lastPresent, long lastTicks, byte lastKind,
        long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_probe_due(
        byte lastPresent, long lastTicks, byte lastKind, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_probe_must_refresh(
        byte deviceProbeDue, byte prevPresent, long prevFirstTicks, long prevLastTicks,
        int prevSamples, byte prevWasRunning,
        long nextFirstTicks, long nextLastTicks, int nextSamples, byte nextWasRunning);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_passive_ram_evaluate(
        byte baselinePresent, double baseline,
        int candCount, double candTotal, byte candMinPresent, double candMin,
        byte candMaxPresent, double candMax,
        int refCount, double refTotal, byte refMinPresent, double refMin,
        byte refMaxPresent, double refMax,
        out byte confirmed, out double benefit, out int reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_passive_ram_regression(
        byte baselinePresent, double baseline,
        int candCount, double candTotal, byte candMinPresent, double candMin,
        byte candMaxPresent, double candMax,
        int refCount, double refTotal, byte refMinPresent, double refMin,
        byte refMaxPresent, double refMax,
        out byte confirmed, out double lost, out int reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ram_outweighs_cpu(
        byte ready, byte accepted, byte regressionConfirmed);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_dangerous_after_applying(
        byte present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam,
        [MarshalAs(UnmanagedType.LPWStr)] string? state,
        byte diskBusyPresent, double diskBusy, byte diskLatencyPresent, double diskLatency,
        int coreSamples, byte peakPresent, double peak, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fresh_available_mib(
        byte present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam,
        [MarshalAs(UnmanagedType.LPWStr)] string? state, byte gameActive,
        byte diskBusyPresent, double diskBusy, byte diskLatencyPresent, double diskLatency,
        int coreSamples, byte peakPresent, double peak,
        byte prevPresent, long prevTicks, byte prevKind,
        byte phasePresent, long phaseTicks, byte phaseKind,
        long nowTicks, byte nowKind, out double mib);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_measured_evaluate(
        [In] AiItemEvidence[] evidence, uint count, long nowTicks, byte nowKind,
        byte includeCounts, [MarshalAs(UnmanagedType.LPWStr)] string? previousTarget,
        out int active, out int recent, out double pp, out double percent,
        out byte targetReuse, [Out] byte[] targetBuffer, uint targetCap, out uint targetLen,
        out byte datePresent, out long dateTicks, out byte dateKind,
        out byte ramPresent, out double ram,
        out int managed, out int sleeping, out int blocked,
        out int managedServices, out int managedTasks, out int managedDrivers);

    internal static bool TryAiDiscoveryIntervalTicks(string? kind, double lastScanMs, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_discovery_interval_ticks(kind, lastScanMs);
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextQuietEpochStart(
        DateTime? previousStartUtc, long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long nowTicks, byte nowKind, out DateTime? start)
    {
        start = null;
        if (count is < 0 or > 4096 || ticks.Length != count ||
            kinds.Length != count || loads.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            int result = spanky_ai_next_quiet_epoch_start(
                (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                nowTicks, nowKind, out long outTicks, out byte outKind);
            if (result is < 0 or > 2) return false;
            if (result == 0) return true;
            if (outKind > 2) return false;
            start = new DateTime(outTicks, (DateTimeKind)outKind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
