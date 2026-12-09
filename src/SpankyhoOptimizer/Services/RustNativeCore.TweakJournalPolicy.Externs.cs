using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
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
}
