using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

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


}
