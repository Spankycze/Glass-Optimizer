// AI power status, ownership and refresh rules.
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
    internal static bool PowerStatusFresh(AdaptivePowerRuntimeStatus? status, DateTime now, TimeSpan? maximumAge)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            DateTime updated = status?.UpdatedUtc ?? DateTime.MinValue;
            int result = spanky_ai_power_status_fresh((byte)(status is null ? 0 : 1), updated.Ticks, (byte)updated.Kind,
                now.Ticks, (byte)now.Kind, (maximumAge ?? TimeSpan.FromSeconds(20)).Ticks);
            if (result == -3) throw new ArgumentOutOfRangeException(nameof(now), "The status freshness deadline exceeds DateTime.MaxValue.");
            return result == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool PowerStatusWriteDue(bool changed, DateTime last, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_status_write_due((byte)(changed ? 1 : 0), last.Ticks, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }
    internal static bool PowerStatusReuse(bool known, bool mutated, string? status, string? preflight)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_status_reuse((byte)(known ? 1 : 0), (byte)(mutated ? 1 : 0),
            status, (uint)(status?.Length ?? 0), preflight, (uint)(preflight?.Length ?? 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerModeInput
    {
        public double Load;
        public double RawLoad;
        public double PackagePower;
        public double Clock;
        public double PredictedTemperature;
        public double Confidence;
        public double Anomaly;
        public long LastIdleExitTicks;
        public long LastTransitionTicks;
        public long NowTicks;
        public int Workload;
        public int Mode;
        public byte GameActive;
        public byte RealIdle;
        public byte UserInputIdle;
        public byte SmartEnabled;
        public byte PreferIdle;
        public byte PackagePowerPresent;
        public byte LastIdleExitKind;
        public byte LastTransitionKind;
        public byte NowKind;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerModeState
    {
        public int PerformanceVotes;
        public int IdleVotes;
        public int ExitVotes;
        public int ThermalVotes;
        public int DeferredTransitions;
    }
    internal static int ChoosePowerMode(PowerModeInput input, ref PowerModeState state)
    {
        RequireRuntimePolicy();
        PowerModeState next = state;
        int mode = RuntimePolicyResult(spanky_ai_power_choose_mode(ref input, ref next));
        if (mode is < 1 or > 3)
            throw new InvalidOperationException("NativeCore returned an invalid power mode; state preserved.");
        state = next;
        return mode;
    }
    internal static (int Epp, int Boost) PowerModeValues(int mode)
    {
        RequireRuntimePolicy();
        int values = RuntimePolicyResult(spanky_ai_power_mode_values(mode));
        return (values & 255, values >> 8);
    }
    internal static int PowerOwnershipOriginal(bool managed, int applied, int original, int current, bool autonomousEpp)
    {
        RequireRuntimePolicy();
        return spanky_ai_power_ownership_original((byte)(managed ? 1 : 0), applied, original, current, (byte)(autonomousEpp ? 1 : 0));
    }
    internal static bool PowerObservedModeCommit(bool changed, bool confirmed, bool samePlan)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_observed_mode_commit((byte)(changed ? 1 : 0), (byte)(confirmed ? 1 : 0), (byte)(samePlan ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool PowerMutationDue(bool eppKnown, int currentEpp, int desiredEpp, bool eppEnabled,
        bool boostKnown, int currentBoost, int desiredBoost, bool boostSuppressed)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_mutation_due((byte)(eppKnown ? 1 : 0), currentEpp, desiredEpp, (byte)(eppEnabled ? 1 : 0),
            (byte)(boostKnown ? 1 : 0), currentBoost, desiredBoost, (byte)(boostSuppressed ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool PowerRefreshDue(long previous, long now, long frequency, TimeSpan interval)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_refresh_due(previous, now, frequency, interval.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }
    internal static bool PowerWallClockDue(DateTime now, DateTime previous, TimeSpan interval, bool force = false)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_wall_clock_due(now.Ticks, previous.Ticks, interval.Ticks, (byte)(force ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_evidence(uint query,
        [MarshalAs(UnmanagedType.LPWStr)] string? value, int length);
    internal static int EppEvidence(uint query, string? value)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 2 ? 86400 : 0;
        try { return RuntimePolicyResult(spanky_ai_epp_evidence(query, value, value?.Length ?? -1)); }
        catch (EntryPointNotFoundException) { _available = false; return query == 2 ? 86400 : 0; }
        catch (DllNotFoundException) { _available = false; return query == 2 ? 86400 : 0; }
        catch (BadImageFormatException) { _available = false; return query == 2 ? 86400 : 0; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_timing(uint query, long previous, long now, long frequency);
    internal static bool EppTiming(uint query, long previous, long now, long frequency)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 0;
        try { return RuntimePolicyResult(spanky_ai_epp_timing(query, previous, now, frequency)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return query == 0; }
        catch (DllNotFoundException) { _available = false; return query == 0; }
        catch (BadImageFormatException) { _available = false; return query == 0; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_activate(byte statistical, byte thermal, byte persisted);
    internal static bool EppActivate(bool statistical, bool thermal, bool persisted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_activate((byte)(statistical ? 1 : 0),
            (byte)(thermal ? 1 : 0), (byte)(persisted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_thermal(double baseline, double candidate, double reference);
    internal static bool EppThermal(double baseline, double candidate, double reference)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_thermal(baseline, candidate, reference) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_time(uint query, long checkedTicks, long nowTicks,
        [MarshalAs(UnmanagedType.LPWStr)] string? evidence, int evidenceLength);
    private static bool EppTimeResult(int result) => result == -3
        ? throw new InvalidOperationException("The evidence deadline exceeds DateTime.MaxValue.")
        : RuntimePolicyResult(result) == 1;
    internal static bool EppTime(uint query, DateTime checkedUtc, DateTime nowUtc, string? evidence = null)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 1;
        try { return EppTimeResult(spanky_ai_epp_time(query, checkedUtc.Ticks, nowUtc.Ticks,
            evidence, evidence?.Length ?? -1)); }
        catch (EntryPointNotFoundException) { _available = false; return query == 1; }
        catch (DllNotFoundException) { _available = false; return query == 1; }
        catch (BadImageFormatException) { _available = false; return query == 1; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_early_abort(
        [MarshalAs(UnmanagedType.LPWStr)] string phase, int phaseLength,
        int baseline, int candidate, int reference,
        [MarshalAs(UnmanagedType.LPWStr)] string reason, int reasonLength);
    internal static bool EppEarlyAbort(string phase, int baseline, int candidate, int reference, string reason)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_early_abort(phase, phase.Length,
            baseline, candidate, reference, reason, reason.Length) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct EppApproval
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Plan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? CurrentPlan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Cpu;
        public int PlanLength, CurrentPlanLength, CpuLength, Epp, Build, CurrentBuild;
        public long CheckedTicks, NowTicks;
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_approval(ref EppApproval state);
    internal static bool EppApprovalPrerequisites(string? plan, string? currentPlan, string? cpu,
        int epp, int build, int currentBuild, DateTime checkedUtc, DateTime nowUtc)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        var state = new EppApproval
        {
            Plan = plan, PlanLength = plan?.Length ?? -1,
            CurrentPlan = currentPlan, CurrentPlanLength = currentPlan?.Length ?? -1,
            Cpu = cpu, CpuLength = cpu?.Length ?? -1, Epp = epp, Build = build, CurrentBuild = currentBuild,
            CheckedTicks = checkedUtc.Ticks, NowTicks = nowUtc.Ticks
        };
        try { return EppTimeResult(spanky_ai_epp_approval(ref state)); }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_identity(
        [MarshalAs(UnmanagedType.LPWStr)] string? cpu, int cpuLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? current, int currentLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? evidence, int evidenceLength);
    internal static bool EppIdentityVerified(string? cpu, string? current, string? evidence)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_identity(cpu, cpu?.Length ?? -1,
            current, current?.Length ?? -1, evidence, evidence?.Length ?? -1) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_preflight(in AiPerformanceEvidence first, byte firstKind,
        in AiPerformanceEvidence second, byte secondKind, byte monotonic);
    internal static bool EppPreflight(AiSystemPerformanceSample first, AiSystemPerformanceSample second, bool monotonic)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            var a = PerformanceEvidence(first);
            var b = PerformanceEvidence(second);
            return EppTimeResult(spanky_ai_epp_preflight(in a, (byte)first.Utc.Kind,
                in b, (byte)second.Utc.Kind, (byte)(monotonic ? 1 : 0)));
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_opportunity_timing(uint query, long first, long now, long frequency,
        byte desired, byte actual, byte firstKind, byte nowKind);
    internal static bool EppOpportunityTiming(uint query, long first, long now, long frequency,
        bool desired = true, bool actual = true, byte firstKind = 0, byte nowKind = 0)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_opportunity_timing(query, first, now, frequency,
            (byte)(desired ? 1 : 0), (byte)(actual ? 1 : 0), firstKind, nowKind) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_epp_preflight_deadline(long current, long frequency, long delayTicks);
    internal static long EppPreflightDeadline(long current, long frequency, TimeSpan delay)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return long.MaxValue;
        try { return spanky_ai_epp_preflight_deadline(current, frequency, delay.Ticks); }
        catch (EntryPointNotFoundException) { _available = false; return long.MaxValue; }
        catch (DllNotFoundException) { _available = false; return long.MaxValue; }
        catch (BadImageFormatException) { _available = false; return long.MaxValue; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_preflight_delay(byte valid, double cpu,
        [MarshalAs(UnmanagedType.LPWStr)] string reason, int reasonLength);
    internal static int EppPreflightRetryDelay(AiSystemPerformanceSample sample)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return 60;
        try
        {
            int result = spanky_ai_epp_preflight_delay((byte)(sample.Valid ? 1 : 0), sample.CpuPercent,
                sample.Reason, sample.Reason?.Length ?? -1);
            return result == 5 ? 5 : 60;
        }
        catch (EntryPointNotFoundException) { _available = false; return 60; }
        catch (DllNotFoundException) { _available = false; return 60; }
        catch (BadImageFormatException) { _available = false; return 60; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_opportunity(uint query, uint flags, double cpu, double temperature);
    internal static int EppOpportunity(uint query, bool enabled, bool balanced, bool gameActive, bool realIdle,
        double cpu, double? temperature, bool scheme, bool stable, bool cooldown, bool trial)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return -1;
        uint flags = (enabled ? 1u : 0) | (balanced ? 2u : 0) | (gameActive ? 4u : 0) | (realIdle ? 8u : 0) |
            (scheme ? 16u : 0) | (stable ? 32u : 0) | (cooldown ? 64u : 0) | (trial ? 128u : 0) | (temperature.HasValue ? 256u : 0);
        try { return spanky_ai_epp_opportunity(query, flags, cpu, temperature ?? 0); }
        catch (EntryPointNotFoundException) { _available = false; return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_foreground_is_comparable(
        long beforeHandle, int beforePid, long afterHandle, int afterPid,
        byte nativeProcessFound, [MarshalAs(UnmanagedType.LPWStr)] string? processName, double cpuPercent);
    internal static bool TryAiEppForegroundIsComparable(
        long beforeHandle, int beforePid, long afterHandle, int afterPid,
        bool nativeProcessFound, string? processName, double cpuPercent, out bool comparable)
    {
        comparable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            comparable = spanky_ai_epp_foreground_is_comparable(
                beforeHandle, beforePid, afterHandle, afterPid,
                (byte)(nativeProcessFound ? 1 : 0), processName, cpuPercent) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_window_can_retry(
        [MarshalAs(UnmanagedType.LPWStr)] string? windowBlocker,
        int previousPhaseRetries, int previousTrialRetries);
    internal static bool TryAiEppWindowCanRetry(
        string? windowBlocker, int previousPhaseRetries, int previousTrialRetries, out bool canRetry)
    {
        canRetry = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            canRetry = spanky_ai_epp_window_can_retry(windowBlocker, previousPhaseRetries, previousTrialRetries) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
