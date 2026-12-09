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
    internal static bool TryAiLogicalCoreIsSustained(int streak, out bool sustained)
    {
        sustained = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            sustained = spanky_ai_logical_core_is_sustained(streak) == 1;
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
    internal static AiItemEvidence ToEvidence(AiSystemRuntimeItemState state)
    {
        EncodeDateTime(state.LastBenefitVerifiedUtc, out long proofTicks, out byte proofKind);
        EncodeDateTime(state.CooldownUntilUtc, out long cooldownTicks, out byte cooldownKind);
        EncodeDateTime(state.FeatureLastConfirmedUseUtc, out long useTicks, out byte useKind);
        EncodeDateTime(state.FeatureLastObservedUtc, out long obsTicks, out byte obsKind);
        return new AiItemEvidence
        {
            Kind = state.Kind,
            Id = state.Id,
            BlockedReason = state.BlockedReason,
            LastAction = state.LastAction,
            PendingMutation = state.PendingMutation,
            BenefitAbs = state.LastVerifiedBenefitAbsolute,
            BenefitPercent = state.LastVerifiedBenefitPercent,
            RamMiB = state.LastVerifiedAvailableRamBenefitMiB ?? double.NaN,
            ProofTicks = proofTicks,
            CooldownTicks = cooldownTicks,
            FeatUseTicks = useTicks,
            FeatObsTicks = obsTicks,
            ProofKind = proofKind,
            CooldownKind = cooldownKind,
            FeatUseKind = useKind,
            FeatObsKind = obsKind,
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            PerformanceVerified = (byte)(state.PerformanceVerified ? 1 : 0),
            Present = 1,
            FeatureUsage = (int)state.FeatureObservedUsage,
            Rollbacks = state.Rollbacks,
            FailedTrials = state.FailedBenefitTrials,
            VerificationSamples = state.VerificationSamples,
            FeatureObservationSamples = state.FeatureObservationSamples,
        };
    }
    internal static void EncodeDateTime(DateTime? value, out long ticks, out byte kind)
    {
        if (value is DateTime dt)
        {
            ticks = dt.Ticks;
            kind = (byte)dt.Kind;
        }
        else
        {
            ticks = 0;
            kind = DtKindNull;
        }
    }
    internal static DateTime? DecodeDateTime(byte present, long ticks, byte kind) =>
        present != 0 && kind <= 2 ? new DateTime(ticks, (DateTimeKind)kind) : null;
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_seconds(
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_candidate_observation_seconds(
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_window_status(
        byte enabled, byte backgroundWorkload, byte quietCpuComparable,
        byte smoothnessAllowed, byte decisionAllowed, byte pendingAba,
        byte stablePressure, byte telemetryFresh, byte recoveryPending, byte realIdle,
        [MarshalAs(UnmanagedType.LPWStr)] string? engineReason);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_candidate_observation_start(
        long nowTicks, byte nowKind, long epochTicks, byte epochKind,
        byte prevPresent, long prevTicks, byte prevKind,
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        ref AiItemEvidence evidence, out long outTicks, out byte outKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_recent_proven_benefit(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_is_passive_observation([In] ref AiItemEvidence evidence);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_recent_demand(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_was_recently_started(
        byte prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, int liveStatus, long nowTicks, byte nowKind);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_next(
        byte prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, long nowTicks, byte nowKind, byte running,
        out long outFirstTicks, out byte outFirstKind, out long outLastTicks, out byte outLastKind,
        out int outSamples, out byte outWasRunning);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_long_stopped_observation(
        long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, long nowTicks);
    internal static bool TryAiObservationSeconds(int configured, string? kind, out int seconds)
    {
        seconds = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_seconds(configured, kind);
            if (result <= 0) return false;
            seconds = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiCandidateObservationSeconds(
        int configured, string? kind, AiItemEvidence evidence,
        long nowTicks, byte nowKind, out int seconds)
    {
        seconds = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_candidate_observation_seconds(
                configured, kind, ref evidence, nowTicks, nowKind);
            if (result <= 0) return false;
            seconds = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiWindowStatus(
        bool enabled, bool backgroundWorkload, bool quietCpuComparable,
        bool smoothnessAllowed, bool decisionAllowed, bool pendingAba,
        bool stablePressure, bool telemetryFresh, bool recoveryPending, bool realIdle,
        string? engineReason, out int code)
    {
        code = 11;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_window_status(
                (byte)(enabled ? 1 : 0), (byte)(backgroundWorkload ? 1 : 0),
                (byte)(quietCpuComparable ? 1 : 0), (byte)(smoothnessAllowed ? 1 : 0),
                (byte)(decisionAllowed ? 1 : 0), (byte)(pendingAba ? 1 : 0),
                (byte)(stablePressure ? 1 : 0), (byte)(telemetryFresh ? 1 : 0),
                (byte)(recoveryPending ? 1 : 0), (byte)(realIdle ? 1 : 0), engineReason);
            if (result is < 0 or > 13) return false;
            code = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiCandidateObservationStart(
        long nowTicks, byte nowKind, long epochTicks, byte epochKind,
        DateTime? previousStartUtc, int configured, string? kind, AiItemEvidence evidence,
        out long outTicks, out byte outKind)
    {
        outTicks = nowTicks; outKind = nowKind;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            if (spanky_ai_candidate_observation_start(
                    nowTicks, nowKind, epochTicks, epochKind,
                    (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                    configured, kind, ref evidence, out long ticks, out byte kindOut) != 0)
                return false;
            if (kindOut > 2) return false;
            outTicks = ticks; outKind = kindOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiHasRecentProvenBenefit(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool proven)
    {
        proven = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_recent_proven_benefit(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            proven = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
