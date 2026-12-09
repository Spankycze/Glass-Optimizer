using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryTweakCoreCommandParallelism(int processorCount, out int parallelism)
    {
        parallelism = 0;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_command_parallelism(processorCount);
            if (result < 0)
                return false;
            parallelism = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreIsDetectionFresh(
        bool isLoaded,
        DateTime? lastVerifiedUtc,
        DateTime nowUtc,
        TimeSpan maxAge,
        out bool isFresh)
    {
        isFresh = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_is_detection_fresh(
                (byte)(isLoaded ? 1 : 0),
                (byte)(lastVerifiedUtc.HasValue ? 1 : 0),
                lastVerifiedUtc?.Ticks ?? 0L,
                nowUtc.Ticks,
                maxAge.Ticks);
            if (result is not (0 or 1))
                return false;
            isFresh = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreClassifyDetectTransition(
        bool resetPending,
        bool wasLoaded,
        bool wasDirty,
        bool detectedValue,
        int prevExecState,
        out int newExecState,
        out bool preserveUserEdit)
    {
        newExecState = -1;
        preserveUserEdit = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_classify_detect_transition(
                (byte)(resetPending ? 1 : 0),
                (byte)(wasLoaded ? 1 : 0),
                (byte)(wasDirty ? 1 : 0),
                (byte)(detectedValue ? 1 : 0),
                prevExecState,
                out int preserve);
            if (result is < TweakCoreExecUnsupported or > TweakCoreExecRequiresElevation ||
                preserve is not (0 or 1))
                return false;
            newExecState = result;
            preserveUserEdit = preserve == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreIsElevationError(
        bool isAuthOrSecurityEx,
        bool hasInnerWin32Ex,
        int innerWin32Code,
        string? message,
        out bool isElevation)
    {
        isElevation = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_is_elevation_error(
                (byte)(isAuthOrSecurityEx ? 1 : 0),
                (byte)(hasInnerWin32Ex ? 1 : 0),
                innerWin32Code,
                message);
            if (result is not (0 or 1))
                return false;
            isElevation = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreClassifyInvalidation(
        bool isNotSupported,
        bool isElevation,
        out int invalidationKind)
    {
        invalidationKind = -1;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_classify_invalidation(
                (byte)(isNotSupported ? 1 : 0),
                (byte)(isElevation ? 1 : 0));
            if (result is < TweakCoreInvalidateUnsupported or > TweakCoreInvalidateFailed)
                return false;
            invalidationKind = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreApplyIntentIsCurrent(
        bool isLoaded,
        bool isBusy,
        bool liveCurrent,
        bool previous,
        bool livePending,
        bool expected,
        out bool isCurrent)
    {
        isCurrent = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_apply_intent_is_current(
                (byte)(isLoaded ? 1 : 0),
                (byte)(isBusy ? 1 : 0),
                (byte)(liveCurrent ? 1 : 0),
                (byte)(previous ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(expected ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            isCurrent = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreClassifyRollbackOutcome(
        bool actual,
        bool previous,
        bool livePending,
        bool expected,
        out int execState,
        out int flags)
    {
        execState = -1;
        flags = 0;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_classify_rollback_outcome(
                (byte)(actual ? 1 : 0),
                (byte)(previous ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(expected ? 1 : 0),
                out flags);
            if (result is < TweakCoreExecUnsupported or > TweakCoreExecRequiresElevation)
                return false;
            execState = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreVerifyRetryDelayMs(int attemptIndex, out int delayMs)
    {
        delayMs = -1;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_verify_retry_delay_ms(attemptIndex);
            if (result < 0)
                return false;
            delayMs = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreClassifyRestoreResync(
        bool livePending,
        bool previousSelection,
        string? reason,
        out int mask)
    {
        mask = 0;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_classify_restore_resync(
                (byte)(livePending ? 1 : 0),
                (byte)(previousSelection ? 1 : 0),
                reason);
            if (result < 0)
                return false;
            mask = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreShouldSyncPendingOnActualResync(
        bool? expectedSelection,
        bool livePending,
        out bool shouldSync)
    {
        shouldSync = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_should_sync_pending_on_actual_resync(
                (byte)(expectedSelection.HasValue ? 1 : 0),
                (byte)(livePending ? 1 : 0),
                (byte)(expectedSelection == true ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            shouldSync = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTweakCoreShouldUseElevatedWorker(
        bool requiresAdmin,
        bool isWorker,
        bool isAdministrator,
        out bool useWorker)
    {
        useWorker = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_tweak_core_should_use_elevated_worker(
                (byte)(requiresAdmin ? 1 : 0),
                (byte)(isWorker ? 1 : 0),
                (byte)(isAdministrator ? 1 : 0));
            if (result is not (0 or 1))
                return false;
            useWorker = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
