// Performance samples, CPU load smoothing, fan targets and idle gates.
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
    private static extern int spanky_ai_quiet_sample_and_next_epoch(
        byte prevPresent, long prevTicks, byte prevKind,
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long nowTicks, byte nowKind, double newLoad,
        out int action, out byte epochPresent, out long epochTicks, out byte epochKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_service_is_critical(string name);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_sample_cpu(byte warmed, ulong idle, ulong previousIdle,
        ulong total, ulong previousTotal);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_coverage(byte warmed, byte cpuReadable, byte memoryReadable,
        byte memoryValid, byte accumulatorValid, double cpu, double total);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_cpu_comparable(byte previousReadable,
        long previousTicks, long nowTicks, ulong previousTotal, ulong total, ulong previousIdle, ulong idle);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_used_memory_mb(ulong totalBytes, ulong availableBytes,
        out double usedMemoryMb);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_temperature(long nowTicks, long updatedTicks,
        byte temperaturePresent, double temperature, out double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fixed_work(out uint output);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_sample_blocker(in AiPerformanceEvidence sample);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_median([In] double[] values, uint count, out double median);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_compare(
        [In] AiPerformanceEvidence[] baseline, uint baselineCount,
        [In] AiPerformanceEvidence[] candidate, uint candidateCount,
        [In] AiPerformanceEvidence[] reference, uint referenceCount, out double improvement);
    internal static bool TryAiPerformanceSampleBlocker(AiSystemPerformanceSample sample, out int reason)
    {
        reason = -1;
        if (!IsAvailable || Version < PerformanceAbi) return false;
        try
        {
            var evidence = PerformanceEvidence(sample);
            reason = spanky_ai_performance_sample_blocker(in evidence);
            return reason is >= 0 and <= 6;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPerformanceMedian(double[] values, out double median)
    {
        median = double.NaN;
        if (!IsAvailable || Version < PerformanceAbi || values.Length > PerformanceMaxSamples) return false;
        try { return spanky_ai_performance_median(values, (uint)values.Length, out median) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPerformanceCompare(
        IReadOnlyList<AiSystemPerformanceSample> baseline, IReadOnlyList<AiSystemPerformanceSample> candidate,
        IReadOnlyList<AiSystemPerformanceSample> reference, out int reason, out double improvement)
    {
        reason = -1;
        improvement = 0;
        if (!IsAvailable || Version < PerformanceAbi || baseline.Count > PerformanceMaxSamples ||
            candidate.Count > PerformanceMaxSamples || reference.Count > PerformanceMaxSamples) return false;
        try
        {
            reason = spanky_ai_performance_compare(
                PerformanceEvidence(baseline), (uint)baseline.Count,
                PerformanceEvidence(candidate), (uint)candidate.Count,
                PerformanceEvidence(reference), (uint)reference.Count, out improvement);
            return reason == 0 || reason is >= 10 and <= 16 or >= 21 and <= 30;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiQuietSampleAndNextEpoch(
        DateTime? previousStartUtc, long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long nowTicks, byte nowKind, double newLoad,
        out int action, out DateTime? start)
    {
        const uint quietSampleAbi = 0x000D6E00;
        action = 0;
        start = null;
        if (count is < 0 or > 4 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < quietSampleAbi)
            return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            int result = spanky_ai_quiet_sample_and_next_epoch(
                (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                nowTicks, nowKind, newLoad, out int value, out byte present,
                out long epochTicks, out byte epochKind);
            if (result != 0 || value is < 0 or > 3 || present > 1) return false;
            if (present != 0 && epochKind > 2) return false;
            action = value;
            start = present != 0 ? new DateTime(epochTicks, (DateTimeKind)epochKind) : null;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fan_target_stabilize(
        int currentAppliedRpm, int requestedRpm, double tempC,
        double predictedTemp10s, double anomalyScore, double confidence, int workload);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fan_rpm_try_average_active(
        [In] int[]? rpms, uint count, out double average);
    internal static bool TryAiFanTargetStabilize(
        int currentAppliedRpm, int requestedRpm, double? temperatureC,
        double predictedTemp10s, double anomalyScore, double confidence,
        AiWorkloadClass workload, out int stabilized)
    {
        stabilized = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            stabilized = spanky_ai_fan_target_stabilize(
                currentAppliedRpm, requestedRpm, temperatureC ?? double.NaN,
                predictedTemp10s, anomalyScore, confidence, (int)workload);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_cpu_load_select(double hardwarePercent, double processPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_load_try_select(
        double hardwarePercent, double processPercent, byte representativeCoverage,
        out double selectedPercent, out byte source);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_cpu_load_smooth(
        double previousLoad, double rawLoad, byte previouslyInitialized,
        byte previousSource, byte currentSource);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_load_is_valid(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_adaptive_idle_is_real(double cpuPercent, byte userInputIdle);
    internal static bool TryAiAdaptiveIdleIsReal(double cpuPercent, bool userInputIdle, out bool realIdle)
    {
        realIdle = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            realIdle = spanky_ai_adaptive_idle_is_real(cpuPercent, (byte)(userInputIdle ? 1 : 0)) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_input_idle_is_confirmed(uint nowTick, uint lastInputTick, double thresholdMs);
    internal static bool TryAiInputIdleIsConfirmed(uint nowTick, uint lastInputTick, TimeSpan threshold, out bool confirmed)
    {
        confirmed = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            confirmed = spanky_ai_input_idle_is_confirmed(nowTick, lastInputTick, threshold.TotalMilliseconds) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
