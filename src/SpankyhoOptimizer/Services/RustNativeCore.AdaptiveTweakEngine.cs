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

    internal const int TweakExecStateNotApplied = 0;
    internal const int TweakExecStateApplied = 1;
    internal const int TweakExecStateRequiresRestart = 2;
    internal const int TweakExecStateFailed = 3;

    internal const int TweakVerifyStatusPendingRestart = 0;
    internal const int TweakVerifyStatusUnverified = 1;
    internal const int TweakVerifyStatusVerifiedRestart = 2;
    internal const int TweakVerifyStatusVerified = 3;

    internal const int TweakVerifyActionVerifiedContinue = 0;
    internal const int TweakVerifyActionDeferredRestartContinue = 1;
    internal const int TweakVerifyActionRollbackAndBreak = 2;

    internal const int TweakTxStatusCommitted = 0;
    internal const int TweakTxStatusRolledBack = 1;
    internal const int TweakTxStatusRollbackFailed = 2;
    internal const int TweakTxStatusPendingRestart = 3;
    internal const int TweakTxStatusFailed = 4;

    internal const int TweakTxSummaryAuditWarnings = 0;
    internal const int TweakTxSummaryVerifiedApply = 1;
    internal const int TweakTxSummaryErrors = 2;

    internal const int TweakRestoreBatchOk = 0;
    internal const int TweakRestoreBatchErrDuplicateOrEmptyId = 1;
    internal const int TweakRestoreBatchErrDuplicateRegistryTarget = 2;
    internal const int TweakRestoreBatchErrMissingRevert = 3;

    internal const int TweakRestorePostUserRestagedFlag = 1 << 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakVerifyTransitionOutput
    {
        public int ExecutionState;
        public int StatusKind;
        public int Action;
        public int SyncPendingToActual;
    }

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

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_engine_is_unsupported_preflight_message(
        [MarshalAs(UnmanagedType.LPWStr)] string? message);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_classify_verify_outcome(
        byte verified,
        byte restartRequired,
        byte actual,
        byte pendingEqualsExpected,
        out TweakVerifyTransitionOutput output);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_should_include_current_in_rollback(
        byte isLoaded,
        byte current,
        byte previous);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_engine_should_record_batch_history(
        int errorCount,
        byte auditStopped,
        int batchLen,
        [MarshalAs(UnmanagedType.LPWStr)] string? historyArea);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_classify_tx_final_status(
        byte auditStopped,
        int errorCount,
        byte rolledBack,
        byte rollbackSucceeded,
        byte deferredRestart,
        out int outSummaryKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_restore_intent_is_current(
        byte isBusy,
        byte liveCurrent,
        byte snapCurrent,
        byte livePending,
        byte snapPending,
        byte liveLoaded,
        byte snapLoaded);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_validate_restore_batch_utf8(
        [In] byte[]? rowsUtf8,
        nuint rowsLen,
        out int outFailedIndex);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_restore_drift_detected(
        byte intentIsLoaded,
        byte verifiedBefore,
        byte liveCurrent,
        byte intentCurrent,
        byte livePending,
        byte intentPending);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_engine_classify_restore_post_state(
        byte restartRequired,
        byte actual,
        byte livePending,
        byte intentPending);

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

    internal static bool TryTweakEngineIsUnsupportedPreflightMessage(
        string? message,
        out bool unsupported)
    {
        unsupported = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_is_unsupported_preflight_message(message);
            if (result is not (0 or 1))
                return false;
            unsupported = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineClassifyVerifyOutcome(
        bool verified,
        bool restartRequired,
        bool actual,
        bool pendingEqualsExpected,
        out TweakVerifyTransitionOutput output)
    {
        output = default;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            return spanky_tweak_engine_classify_verify_outcome(
                (byte)(verified ? 1 : 0),
                (byte)(restartRequired ? 1 : 0),
                (byte)(actual ? 1 : 0),
                (byte)(pendingEqualsExpected ? 1 : 0),
                out output) == 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineShouldIncludeCurrentInRollback(
        bool isLoaded,
        bool current,
        bool previous,
        out bool includeCurrent)
    {
        includeCurrent = true;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_should_include_current_in_rollback(
                (byte)(isLoaded ? 1 : 0),
                (byte)(current ? 1 : 0),
                (byte)(previous ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            includeCurrent = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineShouldRecordBatchHistory(
        int errorCount,
        bool auditStopped,
        int batchLen,
        string? historyArea,
        out bool shouldRecord)
    {
        shouldRecord = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_should_record_batch_history(
                errorCount,
                (byte)(auditStopped ? 1 : 0),
                batchLen,
                historyArea);
            if (result is not (0 or 1))
                return false;
            shouldRecord = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineClassifyTxFinalStatus(
        bool auditStopped,
        int errorCount,
        bool rolledBack,
        bool rollbackSucceeded,
        bool deferredRestart,
        out int statusCode,
        out int summaryKind)
    {
        statusCode = -1;
        summaryKind = -1;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_classify_tx_final_status(
                (byte)(auditStopped ? 1 : 0),
                errorCount,
                (byte)(rolledBack ? 1 : 0),
                (byte)(rollbackSucceeded ? 1 : 0),
                (byte)(deferredRestart ? 1 : 0),
                out summaryKind);
            if (result is < TweakTxStatusCommitted or > TweakTxStatusFailed ||
                summaryKind is < TweakTxSummaryAuditWarnings or > TweakTxSummaryErrors)
                return false;
            statusCode = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineRestoreIntentIsCurrent(
        bool isBusy,
        bool liveCurrent,
        bool snapCurrent,
        bool livePending,
        bool snapPending,
        bool liveLoaded,
        bool snapLoaded,
        out bool isCurrent)
    {
        isCurrent = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_restore_intent_is_current(
                (byte)(isBusy ? 1 : 0),
                (byte)(liveCurrent ? 1 : 0),
                (byte)(snapCurrent ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(snapPending ? 1 : 0),
                (byte)(liveLoaded ? 1 : 0),
                (byte)(snapLoaded ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            isCurrent = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineValidateRestoreBatch(
        string tsvRows,
        out int resultCode,
        out int failedIndex)
    {
        resultCode = -1;
        failedIndex = -1;
        if (tsvRows is null || !IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(tsvRows);
            int result = spanky_tweak_engine_validate_restore_batch_utf8(
                utf8, (nuint)utf8.Length, out failedIndex);
            if (result is < TweakRestoreBatchOk or > TweakRestoreBatchErrMissingRevert)
                return false;
            resultCode = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineRestoreDriftDetected(
        bool intentIsLoaded,
        bool verifiedBefore,
        bool liveCurrent,
        bool intentCurrent,
        bool livePending,
        bool intentPending,
        out bool driftDetected)
    {
        driftDetected = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_restore_drift_detected(
                (byte)(intentIsLoaded ? 1 : 0),
                (byte)(verifiedBefore ? 1 : 0),
                (byte)(liveCurrent ? 1 : 0),
                (byte)(intentCurrent ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(intentPending ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            driftDetected = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakEngineClassifyRestorePostState(
        bool restartRequired,
        bool actual,
        bool livePending,
        bool intentPending,
        out int execStateCode,
        out bool userRestaged)
    {
        execStateCode = -1;
        userRestaged = false;
        if (!IsAvailable || Version < AdaptiveTweakEngineRulesAbi)
            return false;
        try
        {
            int result = spanky_tweak_engine_classify_restore_post_state(
                (byte)(restartRequired ? 1 : 0),
                (byte)(actual ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(intentPending ? 1 : 0));
            if (result < 0)
                return false;
            execStateCode = result & 0x3;
            userRestaged = (result & TweakRestorePostUserRestagedFlag) != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
