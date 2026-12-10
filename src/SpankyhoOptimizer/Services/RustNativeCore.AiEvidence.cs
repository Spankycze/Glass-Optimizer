// Tweak and observation evidence with the date-time encoders.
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
    private static extern int spanky_ai_quiet_window_stable(
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_window_median(
        [In] double[] loads, uint count, out double median);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_usb_hid_device_candidates_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_tweak_section_is_manual(string section, string group);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_tweak_id_is_owned(string id);
    internal const uint ReasonTableCandidateDeferral = 0;
    internal const uint ReasonTablePerformance = 1;
    internal const uint ReasonTableCoverage = 2;
    private const uint ReasonMaxText = 1_048_576;
    private static AiPerformanceEvidence PerformanceEvidence(AiSystemPerformanceSample sample) => new()
    {
        Ticks = sample.Utc.Ticks,
        Cpu = sample.CpuPercent,
        Memory = sample.UsedMemoryMb,
        Delay = sample.SchedulerDelayMs,
        FixedWork = sample.FixedWorkMs,
        Foreground = sample.WorkloadCpuPercent,
        Temperature = sample.TemperatureC ?? 0,
        Workload = sample.WorkloadKey,
        WorkloadLength = (uint)(sample.WorkloadKey?.Length ?? 0),
        Valid = (byte)(sample.Valid ? 1 : 0),
        TemperaturePresent = (byte)(sample.TemperatureC.HasValue ? 1 : 0)
    };
    private static AiPerformanceEvidence[] PerformanceEvidence(IReadOnlyList<AiSystemPerformanceSample> samples)
    {
        var evidence = new AiPerformanceEvidence[samples.Count];
        for (int i = 0; i < evidence.Length; i++)
            evidence[i] = PerformanceEvidence(samples[i]);
        return evidence;
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_window_blocker([In] AiPerformanceEvidence[] window, uint count);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_window_median(
        [In] AiPerformanceEvidence[] window, uint count, uint metric, out double median);
    internal static bool TryAiPerformanceWindowBlocker(IReadOnlyList<AiSystemPerformanceSample> window, out int reason)
    {
        reason = -1;
        if (!IsAvailable || Version < PerformanceAbi || window.Count > PerformanceMaxSamples) return false;
        try
        {
            reason = spanky_ai_performance_window_blocker(PerformanceEvidence(window), (uint)window.Count);
            return reason == 0 || reason is >= 10 and <= 14;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiPerformanceWindowMedian(
        IReadOnlyList<AiSystemPerformanceSample> window, AiSystemPerformancePolicy.WindowMetric metric, out double median)
    {
        median = double.NaN;
        if (!IsAvailable || Version < PerformanceAbi || window.Count > PerformanceMaxSamples) return false;
        try
        {
            return spanky_ai_performance_window_median(
                PerformanceEvidence(window), (uint)window.Count, (uint)metric, out median) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiQuietWindowStable(
        long[] ticks, byte[] kinds, double[] loads, int count, out bool stable)
    {
        stable = false;
        if (count is < 0 or > 4096 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            int result = spanky_ai_quiet_window_stable(ticks, kinds, loads, (uint)count);
            if (result is < 0 or > 1) return false;
            stable = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiQuietWindowMedian(double[] loads, int count, out double median)
    {
        median = double.NaN;
        if (count is < 0 or > 4096 || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            if (spanky_ai_quiet_window_median(loads, (uint)count, out double value) != 0)
                return false;
            median = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_has_elapsed(long since, long now, long frequency, double requiredSeconds);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_may_queue(long last, long now, long frequency);
    internal static bool TryAiTweakHasElapsed(long since, long now, long frequency, TimeSpan required, out bool elapsed)
    {
        elapsed = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            elapsed = spanky_ai_tweak_has_elapsed(since, now, frequency, required.TotalSeconds) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiTweakMayQueue(long last, long now, long frequency, out bool mayQueue)
    {
        mayQueue = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            mayQueue = spanky_ai_tweak_may_queue(last, now, frequency) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiLogicalCoreNextStreak(int previous, double? peakPercent, double overallCpuPercent, out int streak)
    {
        streak = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            streak = spanky_ai_logical_core_next_streak(previous, peakPercent ?? double.NaN, overallCpuPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    private const byte DtKindNull = 255;
    [StructLayout(LayoutKind.Sequential)]
    internal struct AiItemEvidence
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Kind;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Id;
        [MarshalAs(UnmanagedType.LPWStr)] public string? BlockedReason;
        [MarshalAs(UnmanagedType.LPWStr)] public string? LastAction;
        [MarshalAs(UnmanagedType.LPWStr)] public string? PendingMutation;
        public double BenefitAbs;
        public double BenefitPercent;
        public double RamMiB;
        public long ProofTicks;
        public long CooldownTicks;
        public long FeatUseTicks;
        public long FeatObsTicks;
        public byte ProofKind;
        public byte CooldownKind;
        public byte FeatUseKind;
        public byte FeatObsKind;
        public byte Managed;
        public byte Sleeping;
        public byte PerformanceVerified;
        public byte Present;
        public int FeatureUsage;
        public int Rollbacks;
        public int FailedTrials;
        public int VerificationSamples;
        public int FeatureObservationSamples;
    }
}
