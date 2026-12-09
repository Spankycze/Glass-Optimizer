using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    private const uint AdaptiveTweakEngineRulesAbi = 0x000D8F00;

    internal const int AdaptiveBlockerKeepExisting = 0;

    internal const int AdaptiveBlockerCpuEvidenceUnavailable = 1;

    internal const int AdaptiveBlockerNone = 2;

    internal const int AdaptiveBlockerFormatTopProcess = 3;

    internal const int AdaptiveTransitionFlagAdaptive = 1 << 0;

    internal const int AdaptiveTransitionFlagShouldEnter = 1 << 1;

    internal const int AdaptiveTransitionFlagModeChanging = 1 << 2;

    internal const int AdaptiveReadbackFlagTargetEppConfirmed = 1 << 0;

    internal const int AdaptiveReadbackFlagNativeTransitionVerified = 1 << 1;

    internal const int AdaptiveStatusModeObservationAiOff = 0;

    internal const int AdaptiveStatusModeObservationNoPlan = 1;

    internal const int AdaptiveStatusModeObservationEppUnverified = 2;

    internal const int AdaptiveStatusModeIdle = 3;

    internal const int AdaptiveStatusModeBalanced = 4;

    internal const int AdaptiveStatusModePerformance = 5;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_classify_blocker(
        byte cpuLoadKnown,
        byte topProcessBlank,
        byte reuseSnapshot,
        byte prevCpuLoadKnown);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_evaluate_transition_gate(
        byte powerManaged,
        byte tunerPlanActive,
        int desiredMode,
        int currentMode,
        byte verifyDue,
        int actualTunerEpp,
        int learnedEpp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_needs_ownership_check(
        byte eppKnown,
        int currentEpp,
        int targetEpp,
        byte boostKnown,
        int currentBoost,
        int targetBoost,
        byte modeChanging);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_classify_apply_readback(
        byte applied,
        byte eppOrBoostDue,
        byte modeChanging,
        byte initialTargetEppConfirmed,
        byte actualEppReadable,
        int appliedEpp,
        int targetEpp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_classify_status_mode(
        byte powerManaged,
        byte statusPlanActive,
        int runtimeMode);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_should_log_runtime_diagnostics(
        byte diagEnabled,
        long elapsedSinceLastLogTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_power_evaluate_cooling_limit(
        byte auto65Enabled,
        byte tempPresent,
        double tempC,
        [In] int[]? fanRpms,
        nuint fanCount,
        long elapsedSinceLastLogTicks,
        out int outMaxFan);

    internal static bool TryAdaptivePowerClassifyBlocker(
        bool cpuLoadKnown,
        bool topProcessBlank,
        bool reuseSnapshot,
        bool prevCpuLoadKnown,
        out int blockerKind)
    {
        blockerKind = -1;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_classify_blocker(
                (byte)(cpuLoadKnown ? 1 : 0),
                (byte)(topProcessBlank ? 1 : 0),
                (byte)(reuseSnapshot ? 1 : 0),
                (byte)(prevCpuLoadKnown ? 1 : 0));
            if (result is < AdaptiveBlockerKeepExisting or > AdaptiveBlockerFormatTopProcess)
                return false;
            blockerKind = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerEvaluateTransitionGate(
        bool powerManaged,
        bool tunerPlanActive,
        int desiredMode,
        int currentMode,
        bool verifyDue,
        int actualTunerEpp,
        int learnedEpp,
        out int mask)
    {
        mask = 0;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_evaluate_transition_gate(
                (byte)(powerManaged ? 1 : 0),
                (byte)(tunerPlanActive ? 1 : 0),
                desiredMode,
                currentMode,
                (byte)(verifyDue ? 1 : 0),
                actualTunerEpp,
                learnedEpp);
            if (result < 0)
                return false;
            mask = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerNeedsOwnershipCheck(
        bool eppKnown,
        int currentEpp,
        int targetEpp,
        bool boostKnown,
        int currentBoost,
        int targetBoost,
        bool modeChanging,
        out bool needed)
    {
        needed = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_needs_ownership_check(
                (byte)(eppKnown ? 1 : 0),
                currentEpp,
                targetEpp,
                (byte)(boostKnown ? 1 : 0),
                currentBoost,
                targetBoost,
                (byte)(modeChanging ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            needed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerClassifyApplyReadback(
        bool applied,
        bool eppOrBoostDue,
        bool modeChanging,
        bool initialTargetEppConfirmed,
        bool actualEppReadable,
        int appliedEpp,
        int targetEpp,
        out bool targetEppConfirmed,
        out bool nativeTransitionVerified)
    {
        targetEppConfirmed = initialTargetEppConfirmed;
        nativeTransitionVerified = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_classify_apply_readback(
                (byte)(applied ? 1 : 0),
                (byte)(eppOrBoostDue ? 1 : 0),
                (byte)(modeChanging ? 1 : 0),
                (byte)(initialTargetEppConfirmed ? 1 : 0),
                (byte)(actualEppReadable ? 1 : 0),
                appliedEpp,
                targetEpp);
            if (result < 0)
                return false;
            targetEppConfirmed = (result & AdaptiveReadbackFlagTargetEppConfirmed) != 0;
            nativeTransitionVerified = (result & AdaptiveReadbackFlagNativeTransitionVerified) != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerClassifyStatusMode(
        bool powerManaged,
        bool statusPlanActive,
        int runtimeMode,
        out int statusModeCode)
    {
        statusModeCode = -1;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_classify_status_mode(
                (byte)(powerManaged ? 1 : 0),
                (byte)(statusPlanActive ? 1 : 0),
                runtimeMode);
            if (result is < AdaptiveStatusModeObservationAiOff or > AdaptiveStatusModePerformance)
                return false;
            statusModeCode = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerShouldLogRuntimeDiagnostics(
        bool diagEnabled,
        TimeSpan elapsedSinceLastLog,
        out bool shouldLog)
    {
        shouldLog = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_should_log_runtime_diagnostics(
                (byte)(diagEnabled ? 1 : 0),
                elapsedSinceLastLog.Ticks);
            if (result is not (0 or 1))
                return false;
            shouldLog = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAdaptivePowerEvaluateCoolingLimit(
        bool auto65Enabled,
        double? tempC,
        int[]? fanRpms,
        TimeSpan elapsedSinceLastLog,
        out bool shouldLog,
        out int maxFan)
    {
        shouldLog = false;
        maxFan = 0;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_adaptive_power_evaluate_cooling_limit(
                (byte)(auto65Enabled ? 1 : 0),
                (byte)(tempC.HasValue ? 1 : 0),
                tempC ?? double.NaN,
                fanRpms,
                (nuint)(fanRpms?.Length ?? 0),
                elapsedSinceLastLog.Ticks,
                out maxFan);
            if (result is not (0 or 1))
                return false;
            shouldLog = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
