using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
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
