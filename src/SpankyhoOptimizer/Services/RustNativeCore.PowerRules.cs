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
    [StructLayout(LayoutKind.Sequential)]
    private struct EppApproval
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Plan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? CurrentPlan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Cpu;
        public int PlanLength, CurrentPlanLength, CpuLength, Epp, Build, CurrentBuild;
        public long CheckedTicks, NowTicks;
    }
}
