using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint TweakJournalPolicyAbi = 0x000D9000;

    internal const int TweakCoreExecUnsupported = 0;
    internal const int TweakCoreExecNotApplied = 1;
    internal const int TweakCoreExecApplied = 2;
    internal const int TweakCoreExecFailed = 3;
    internal const int TweakCoreExecRequiresRestart = 4;
    internal const int TweakCoreExecRequiresElevation = 5;

    internal const int TweakCoreInvalidateUnsupported = 0;
    internal const int TweakCoreInvalidateRequiresElevation = 1;
    internal const int TweakCoreInvalidateFailed = 2;

    internal const int TweakCoreRollbackFlagMatchedPrevious = 1 << 0;
    internal const int TweakCoreRollbackFlagSyncPending = 1 << 1;

    internal const int TweakCoreRestoreResyncFlagUserRestaged = 1 << 0;
    internal const int TweakCoreRestoreResyncFlagSyncPending = 1 << 1;
    internal const int TweakCoreRestoreResyncFlagCancelledStatus = 1 << 2;

    internal const int JournalDecodeOk = 0;
    internal const int JournalDecodeBufferTooSmall = 1;
    internal const int JournalDecodeMalformedUnicode = 2;

    internal const int PresetValidateOk = 0;
    internal const int PresetValidateInvalidExclusion = 1;

    internal const int PresetNormalizeOk = 0;
    internal const int PresetNormalizeBufferTooSmall = 1;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_command_parallelism(int processorCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_is_detection_fresh(
        byte isLoaded,
        byte hasLastVerified,
        long lastVerifiedTicks,
        long nowTicks,
        long maxAgeTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_classify_detect_transition(
        byte resetPending,
        byte wasLoaded,
        byte wasDirty,
        byte detectedValue,
        int prevExecState,
        out int outPreserveUserEdit);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_core_is_elevation_error(
        byte isAuthOrSecurityEx,
        byte hasInnerWin32Ex,
        int innerWin32Code,
        [MarshalAs(UnmanagedType.LPWStr)] string? message);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_classify_invalidation(
        byte isNotSupported,
        byte isElevation);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_apply_intent_is_current(
        byte isLoaded,
        byte isBusy,
        byte liveCurrent,
        byte previous,
        byte livePending,
        byte expected);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_classify_rollback_outcome(
        byte actual,
        byte previous,
        byte livePending,
        byte expected,
        out int outFlags);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_verify_retry_delay_ms(int attemptIndex);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_core_classify_restore_resync(
        byte livePending,
        byte previousSelection,
        [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_should_sync_pending_on_actual_resync(
        byte hasExpected,
        byte livePending,
        byte expectedSelection);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_core_should_use_elevated_worker(
        byte requiresAdmin,
        byte isWorker,
        byte isAdministrator);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_journal_can_reuse_rejected(
        byte stampsEqual,
        long lastAttemptTicks,
        long nowTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_journal_decode_strict_utf8(
        ref byte input,
        nuint inputLen,
        [Out] byte[]? outUtf8,
        nuint outCap,
        out nuint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_safe_preset_allows_utf8(
        byte isUntrusted,
        byte hasExclusions,
        [In] byte[]? exclusionsUtf8,
        nuint exclusionsLen,
        int itemCount,
        [In] byte[]? tweakIdUtf8,
        nuint tweakIdLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_safe_preset_validate_exclusions_utf8(
        [In] byte[]? exclusionsUtf8,
        nuint exclusionsLen,
        int itemCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_safe_preset_normalize_exclusions_utf8(
        [In] byte[]? exclusionsUtf8,
        nuint exclusionsLen,
        int itemCount,
        [Out] byte[]? outUtf8,
        nuint outCap,
        out nuint outLen);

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

    internal static bool TryAiJournalCanReuseRejected(
        bool stampsEqual,
        DateTime lastAttemptUtc,
        DateTime nowUtc,
        out bool canReuse)
    {
        canReuse = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_ai_journal_can_reuse_rejected(
                (byte)(stampsEqual ? 1 : 0),
                lastAttemptUtc.Ticks,
                nowUtc.Ticks);
            if (result is not (0 or 1))
                return false;
            canReuse = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiJournalDecodeStrictText(
        ReadOnlySpan<byte> bytes,
        out string text,
        out bool malformedUnicode)
    {
        text = string.Empty;
        malformedUnicode = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            byte emptySentinel = 0;
            ref byte inputRef = ref (bytes.IsEmpty
                ? ref emptySentinel
                : ref MemoryMarshal.GetReference(bytes));

            int initialCap = bytes.Length == 0 ? 0 : Math.Max(bytes.Length, 64);
            byte[]? buffer = initialCap == 0 ? null : new byte[initialCap];
            int status = spanky_ai_journal_decode_strict_utf8(
                ref inputRef,
                (nuint)bytes.Length,
                buffer,
                (nuint)initialCap,
                out nuint outLen);

            if (status == JournalDecodeBufferTooSmall)
            {
                if (outLen > int.MaxValue)
                    return false;
                buffer = new byte[(int)outLen];
                status = spanky_ai_journal_decode_strict_utf8(
                    ref inputRef,
                    (nuint)bytes.Length,
                    buffer,
                    outLen,
                    out outLen);
            }

            if (status == JournalDecodeMalformedUnicode)
            {
                malformedUnicode = true;
                return true;
            }
            if (status != JournalDecodeOk)
                return false;

            text = outLen == 0 || buffer is null
                ? string.Empty
                : Encoding.UTF8.GetString(buffer, 0, (int)outLen);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static bool TryEncodeNewlineItems(
        IReadOnlyList<string> items,
        out byte[]? utf8,
        out int count)
    {
        utf8 = null;
        count = items.Count;
        if (count == 0)
            return true;

        var sb = new StringBuilder(count * 24);
        for (int i = 0; i < count; i++)
        {
            string? item = items[i];
            if (item is null || item.Contains('\n'))
                return false;
            if (i > 0)
                sb.Append('\n');
            sb.Append(item);
        }
        utf8 = Encoding.UTF8.GetBytes(sb.ToString());
        return true;
    }

    internal static bool TrySafePresetAllows(
        bool isUntrusted,
        string[]? excludedTweakIds,
        string? tweakId,
        out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi || tweakId is null)
            return false;
        if (isUntrusted || excludedTweakIds is null)
        {
            try
            {
                int quick = spanky_safe_preset_allows_utf8(
                    (byte)(isUntrusted ? 1 : 0),
                    (byte)(excludedTweakIds is not null ? 1 : 0),
                    null,
                    0,
                    0,
                    null,
                    0);
                if (quick is not (0 or 1))
                    return false;
                allowed = quick == 1;
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { _available = false; return false; }
            catch (BadImageFormatException) { _available = false; return false; }
        }

        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        byte[] idBytes = Encoding.UTF8.GetBytes(tweakId);
        try
        {
            int result = spanky_safe_preset_allows_utf8(
                0,
                1,
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount,
                idBytes,
                (nuint)idBytes.Length);
            if (result is not (0 or 1))
                return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySafePresetValidateExclusions(
        string[] excludedTweakIds,
        out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        try
        {
            int result = spanky_safe_preset_validate_exclusions_utf8(
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount);
            if (result is not (PresetValidateOk or PresetValidateInvalidExclusion))
                return false;
            valid = result == PresetValidateOk;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySafePresetNormalizeExclusions(
        IReadOnlyList<string> excludedTweakIds,
        out string[] normalized)
    {
        normalized = Array.Empty<string>();
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        if (itemCount == 0)
            return true;

        try
        {
            int initialCap = Math.Max(exclBytes?.Length ?? 0, 64);
            byte[] buffer = new byte[initialCap];
            int status = spanky_safe_preset_normalize_exclusions_utf8(
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount,
                buffer,
                (nuint)buffer.Length,
                out nuint outLen);

            if (status == PresetNormalizeBufferTooSmall)
            {
                if (outLen > int.MaxValue)
                    return false;
                buffer = new byte[(int)outLen];
                status = spanky_safe_preset_normalize_exclusions_utf8(
                    exclBytes,
                    (nuint)(exclBytes?.Length ?? 0),
                    itemCount,
                    buffer,
                    outLen,
                    out outLen);
            }

            if (status != PresetNormalizeOk)
                return false;

            if (outLen == 0)
            {
                normalized = Array.Empty<string>();
                return true;
            }
            string joined = Encoding.UTF8.GetString(buffer, 0, (int)outLen);
            normalized = joined.Split('\n');
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
