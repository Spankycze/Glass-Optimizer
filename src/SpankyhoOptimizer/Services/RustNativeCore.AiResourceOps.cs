using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint AiResourceOpsAbi = 0x000D8F00;
    private static int _aiResourceOpsAbi = -1;

    internal const int AiOpsItemKindUnknown = 0;
    internal const int AiOpsItemKindService = 1;
    internal const int AiOpsItemKindTask = 2;
    internal const int AiOpsItemKindDriver = 3;

    internal const int DriverDispObserve = 0;
    internal const int DriverDispBlockNotInstalled = 1;
    internal const int DriverDispBlockUntrustedOwned = 2;
    internal const int DriverDispBlockUntrustedUnowned = 3;
    internal const int DriverDispBlockIneligibleType = 4;
    internal const int DriverDispBlockUnknownStartRetain = 5;
    internal const int DriverDispRestoreHoldExpired = 6;
    internal const int DriverDispBlockHoldMissingOriginal = 7;
    internal const int DriverDispRestoreAttachedDevice = 8;
    internal const int DriverDispBlockAttachedMissingOriginal = 9;
    internal const int DriverDispRelinquishExternalRestore = 10;
    internal const int DriverDispResetObservation = 11;
    internal const int DriverDispBlockIneligibleStart = 12;
    internal const int DriverDispBlockAttachedActive = 13;

    internal const int SvcPreProceed = 0;
    internal const int SvcPreResetObservation = 1;
    internal const int SvcPreBlockUntrustedOwned = 2;
    internal const int SvcPreBlockUntrustedUnowned = 3;

    internal const int SvcPostObserve = 0;
    internal const int SvcPostBlockUnknownStartRetain = 1;
    internal const int SvcPostWakeupRelinquishExternal = 2;
    internal const int SvcPostWakeupRestoreOwned = 3;
    internal const int SvcPostVerifiedExternalOverride = 4;
    internal const int SvcPostHoldReleaseCheck = 5;
    internal const int SvcPostBlockRecentDemand = 6;
    internal const int SvcPostResetObservation = 7;
    internal const int SvcPostBlockCannotStop = 8;
    internal const int SvcPostBlockRunningDependents = 9;

    internal const int TaskRestoreRejectMissingOriginal = 0;
    internal const int TaskRestoreAbandonExternalReenable = 1;
    internal const int TaskRestoreAbandonExternalDisableRefA = 2;
    internal const int TaskRestoreEnableAndVerify = 3;
    internal const int TaskRestoreAlreadyEnabledRelinquish = 4;

    internal const int RecoverPreserveUnownedPending = 1;
    internal const int RecoverWriteAheadIntent = 2;
    internal const int RecoverTaskAbandonMismatch = 3;
    internal const int RecoverTaskRestoreSchedule = 4;
    internal const int RecoverTaskRelinquishUnknownOrig = 5;
    internal const int RecoverSvcThrowUnknownStart = 6;
    internal const int RecoverSvcRelinquishExtOverride = 7;
    internal const int RecoverSvcAbandonMismatch = 8;
    internal const int RecoverSvcRelinquishRefARetained = 9;
    internal const int RecoverSvcRestoreTrial = 10;

    internal const int SvcRestoreFlagWriteStart = 1 << 0;
    internal const int SvcRestoreFlagStartService = 1 << 1;

    internal const int SvcApplyRejectCannotStop = -2;
    internal const int SvcApplyFlagStopService = 1 << 0;
    internal const int SvcApplyFlagDemoteAutoToDemand = 1 << 1;

    private static bool AiResourceOpsAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiResourceOpsAbi < 0)
                _aiResourceOpsAbi = Version >= AiResourceOpsAbi ? 1 : 0;
            return _aiResourceOpsAbi == 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiDriverDispositionInputNative
    {
        public byte Managed;
        public byte Sleeping;
        public byte Installed;
        public byte WindowsOwned;
        public byte TypeEligible;
        public byte AttachedDevice;
        public byte ShouldReleaseHold;
        public byte OriginalIsDemand;
        public byte CanRestoreAttached;
        public byte QuietEnough;
        public byte StartTypeEligible;
        public byte Reserved0;
        public int StartType;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiServicePostControllerInputNative
    {
        public byte Managed;
        public byte Sleeping;
        public byte PerformanceVerified;
        public byte StatusRunning;
        public byte WakeupRestoreOwned;
        public byte StartModeStillOwned;
        public byte ShouldReleaseHold;
        public byte HasRecentDemand;
        public byte QuietEnough;
        public byte CanStop;
        public byte HasRunningDependents;
        public byte Reserved0;
        public int LiveStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiInterruptedRecoveryInputNative
    {
        public byte IsUnownedPending;
        public byte IsPending;
        public byte HasMismatch;
        public byte OriginalTaskEnabledTrue;
        public byte StartUnknown;
        public byte StartStillOwned;
        public byte IsReferenceA;
        public byte Reserved0;
        public int ItemKind;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_bg_preference_from_flags(ulong flags, int slot, int defCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_bg_is_canonical_pref_noop(
        byte isUntrusted,
        byte existingPresent,
        byte sequenceEqual,
        int currentPref,
        int requestedPref);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_bg_same_startup_locator(
        [In] byte[] expectedBuf,
        nuint expectedLen,
        [In] byte[] currentBuf,
        nuint currentLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_is_within_monotonic_interval(
        long lastStamp,
        long nowStamp,
        long frequency,
        long intervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_should_run_monotonic_deep_scan(
        long lastStamp,
        long nowStamp,
        long frequency,
        long intervalTicks,
        out long outNewStamp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_is_within_recent_interval(
        long lastUtcTicks,
        long nowUtcTicks,
        long intervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_ops_classify_item_kind(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_classify_driver_disposition(
        in AiDriverDispositionInputNative input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_service_baseline_stable(double baselineLoad);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_service_pre_controller_gate(
        byte managed,
        byte sleeping,
        byte statusRunning,
        byte quietEnough,
        byte windowsOwned);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_service_post_controller_gate(
        in AiServicePostControllerInputNative input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_plan_task_schedule_restore(
        byte originalTaskEnabledTrue,
        byte currentEnabled,
        byte isReferenceA);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_plan_interrupted_recovery(
        in AiInterruptedRecoveryInputNative input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_plan_service_restore_writes(
        byte originalStartPresent,
        int originalStart,
        int liveStart,
        byte wasRunningBefore,
        byte isStopped);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ops_plan_service_candidate_apply(
        byte isStopped,
        byte canStop,
        byte originalStartPresent,
        int originalStart);

    // ========================================================================
    // Managed Wrappers
    // ========================================================================

    internal static bool TryGetBgPreferenceFromFlags(
        ulong flags,
        int slot,
        int defCount,
        out BackgroundAppPreference preference)
    {
        preference = BackgroundAppPreference.Unknown;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_bg_preference_from_flags(flags, slot, defCount);
            if (verdict is < 0 or > 2)
                return false;
            preference = (BackgroundAppPreference)verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsBgCanonicalPreferenceNoOp(
        bool isUntrusted,
        bool existingPresent,
        bool sequenceEqual,
        BackgroundAppPreference currentPref,
        BackgroundAppPreference requestedPref,
        out bool isNoOp)
    {
        isNoOp = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_bg_is_canonical_pref_noop(
                (byte)(isUntrusted ? 1 : 0),
                (byte)(existingPresent ? 1 : 0),
                (byte)(sequenceEqual ? 1 : 0),
                (int)currentPref,
                (int)requestedPref);
            if (verdict is not (0 or 1))
                return false;
            isNoOp = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    private static byte[] EncodeStartupLocator(StartupEntry entry)
    {
        using var ms = new MemoryStream(128);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.Hive);
        ms.Write(lenBuf);
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.View);
        ms.Write(lenBuf);
        WriteOptUtf8(ms, entry.Id, lenBuf);
        WriteOptUtf8(ms, entry.Name, lenBuf);
        WriteOptUtf8(ms, entry.RunPath, lenBuf);
        WriteOptUtf8(ms, entry.SourceKind, lenBuf);
        WriteOptUtf8(ms, entry.SourceId, lenBuf);
        return ms.ToArray();
    }

    private static void WriteOptUtf8(MemoryStream ms, string? value, Span<byte> lenBuf)
    {
        if (value is null)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, uint.MaxValue);
            ms.Write(lenBuf);
            return;
        }
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)bytes.Length);
        ms.Write(lenBuf);
        ms.Write(bytes);
    }

    internal static bool TrySameBgStartupLocator(StartupEntry expected, StartupEntry current, out bool same)
    {
        same = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            byte[] expBytes = EncodeStartupLocator(expected);
            byte[] curBytes = EncodeStartupLocator(current);
            int verdict = spanky_ai_ops_bg_same_startup_locator(
                expBytes, (nuint)expBytes.Length, curBytes, (nuint)curBytes.Length);
            if (verdict is not (0 or 1))
                return false;
            same = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinMonotonicInterval(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_monotonic_interval(
                lastStamp, nowStamp, frequency, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryShouldRunMonotonicDeepScan(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool shouldRun,
        out long newStamp)
    {
        shouldRun = false;
        newStamp = lastStamp;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_should_run_monotonic_deep_scan(
                lastStamp, nowStamp, frequency, interval.Ticks, out newStamp);
            if (verdict is not (0 or 1))
                return false;
            shouldRun = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinRecentInterval(
        DateTime lastUtc,
        DateTime nowUtc,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_recent_interval(
                lastUtc.Ticks, nowUtc.Ticks, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyAiOpsItemKind(string? kind, out int kindCode)
    {
        kindCode = AiOpsItemKindUnknown;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_classify_item_kind(kind);
            if (verdict is < 0 or > 3)
                return false;
            kindCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyDriverDisposition(
        in AiDriverDispositionInputNative input,
        out int disposition)
    {
        disposition = DriverDispObserve;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_classify_driver_disposition(in input);
            if (verdict is < 0 or > DriverDispBlockAttachedActive)
                return false;
            disposition = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsServiceBaselineStable(double baselineLoad, out bool stable)
    {
        stable = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_baseline_stable(baselineLoad);
            if (verdict is not (0 or 1))
                return false;
            stable = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateServicePreControllerGate(
        bool managed,
        bool sleeping,
        bool statusRunning,
        bool quietEnough,
        bool windowsOwned,
        out int gateCode)
    {
        gateCode = SvcPreProceed;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_pre_controller_gate(
                (byte)(managed ? 1 : 0),
                (byte)(sleeping ? 1 : 0),
                (byte)(statusRunning ? 1 : 0),
                (byte)(quietEnough ? 1 : 0),
                (byte)(windowsOwned ? 1 : 0));
            if (verdict is < 0 or > SvcPreBlockUntrustedUnowned)
                return false;
            gateCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateServicePostControllerGate(
        in AiServicePostControllerInputNative input,
        out int gateCode)
    {
        gateCode = SvcPostObserve;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_post_controller_gate(in input);
            if (verdict is < 0 or > SvcPostBlockRunningDependents)
                return false;
            gateCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanTaskScheduleRestore(
        bool originalTaskEnabledTrue,
        bool currentEnabled,
        bool isReferenceA,
        out int planCode)
    {
        planCode = TaskRestoreRejectMissingOriginal;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_task_schedule_restore(
                (byte)(originalTaskEnabledTrue ? 1 : 0),
                (byte)(currentEnabled ? 1 : 0),
                (byte)(isReferenceA ? 1 : 0));
            if (verdict is < 0 or > TaskRestoreAlreadyEnabledRelinquish)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanInterruptedRecovery(
        in AiInterruptedRecoveryInputNative input,
        out int planCode)
    {
        planCode = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_interrupted_recovery(in input);
            if (verdict is < RecoverPreserveUnownedPending or > RecoverSvcRestoreTrial)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanServiceRestoreWrites(
        int? originalStart,
        int liveStart,
        bool wasRunningBefore,
        bool isStopped,
        out int writeMask)
    {
        writeMask = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_service_restore_writes(
                (byte)(originalStart.HasValue ? 1 : 0),
                originalStart ?? 0,
                liveStart,
                (byte)(wasRunningBefore ? 1 : 0),
                (byte)(isStopped ? 1 : 0));
            if (verdict is < 0 or > 3)
                return false;
            writeMask = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanServiceCandidateApply(
        bool isStopped,
        bool canStop,
        int? originalStart,
        out int planCode)
    {
        planCode = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_service_candidate_apply(
                (byte)(isStopped ? 1 : 0),
                (byte)(canStop ? 1 : 0),
                (byte)(originalStart.HasValue ? 1 : 0),
                originalStart ?? 0);
            if (verdict != SvcApplyRejectCannotStop && verdict is < 0 or > 3)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
