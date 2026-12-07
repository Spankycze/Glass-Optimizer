using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint ThirdPartyIdleExtAbi = 0x000D8F00;
    private static int _thirdPartyIdleExtAbi = -1;

    private static bool ThirdPartyIdleExtAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_thirdPartyIdleExtAbi < 0)
                _thirdPartyIdleExtAbi = Version >= ThirdPartyIdleExtAbi ? 1 : 0;
            return _thirdPartyIdleExtAbi == 1;
        }
    }

    internal const int ThirdPartyFeedbackPruneKeep = 0;
    internal const int ThirdPartyFeedbackPruneEvictPass2 = 1;
    internal const int ThirdPartyFeedbackPruneEvictPass1 = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ThirdPartyPassiveReferenceNativeInput
    {
        public byte Enabled;
        public byte ServicesEnabled;
        public byte TrustedPreferences;
        public byte UserKeepsApp;
        public byte NoGainRollback;
        public byte AppActive;
        public byte CanOptimizeNow;
        public byte GameActive;
        public byte OwnerIsService;
        public byte OwnerPending;
        public byte AppliedUtcKind;
        public byte ExternallyRestored;
        public byte PriorPositiveTrend;
        public byte HasBaselineCpu;
        public byte HasBaselineRam;
        public byte Reserved;
        public int FeedbackSamples;
        public int Reserved2;
        public long AppliedUtcTicks;
        public long NowUtcTicks;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ThirdPartyOwnerTelemetryNativeInput
    {
        public int FeedbackSamples;
        public byte HasBaselineCpu;
        public byte HasBaselineRam;
        public byte HasMinCpu;
        public byte HasMaxCpu;
        public byte HasMinRam;
        public byte HasMaxRam;
        public byte LastSampleKind;
        public byte Pending;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public byte Reserved3;
        public double SumCpuPercent;
        public double SumRamMiB;
        public double BaselineCpuPercent;
        public double BaselineRamMiB;
        public double MinCpuPercent;
        public double MaxCpuPercent;
        public double MinRamMiB;
        public double MaxRamMiB;
        public long AppliedUtcTicks;
        public long LastSampleUtcTicks;
        public long NowUtcTicks;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_cpu_interval_usage(
        double prevCpuSec,
        double currCpuSec,
        double wallSec,
        int logicalProcessors,
        out double outDeltaSec,
        out double outAllCoresPct);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_is_ui_feedback_eligible(
        long updatedUtcTicks,
        long nowUtcTicks,
        byte isDeferredStartupVerdict,
        byte hasActiveStartupOwnerSameApp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_should_emit_perf_report(
        long reportAtUtcTicks,
        long nowUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_should_reset_idle_observation(
        byte enabled,
        byte canOptimizeNow,
        byte allowInactiveAppObservation,
        byte gameActive);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_is_within_active_scan_cooldown(
        byte configurationChanged,
        byte journalHealthy,
        byte enabled,
        int ownedCount,
        long lastScanUtcTicks,
        long nowUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_should_keep_owned_entry(
        byte withinHold,
        byte trustedPreferences,
        byte noGainRollback,
        byte ownerPending,
        byte appActive,
        byte userKeepsApp,
        byte externallyRestored);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_allow_passive_reference(
        ref ThirdPartyPassiveReferenceNativeInput input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_classify_restore_reason(
        byte userKeepsApp,
        byte noGainRollback,
        byte appActive,
        byte externallyRestored);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_third_party_is_same_startup_slot(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceKind,
        byte isCurrentUser,
        int rowView,
        int ownerView,
        [MarshalAs(UnmanagedType.LPWStr)] string? rowName,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerName,
        [MarshalAs(UnmanagedType.LPWStr)] string? rowRunPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerRunPath);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_third_party_validate_startup_commit_identity(
        byte enabled,
        byte isCurrentUser,
        int view,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? name,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_third_party_validate_startup_restore_identity(
        byte ownerIsStartup,
        byte ownerOriginalEnabled,
        byte entryEnabled,
        byte entryIsCurrentUser,
        int entryView,
        int ownerView,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerRunPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryRunPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerName,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryName,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerCommand,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryCommand,
        [MarshalAs(UnmanagedType.LPWStr)] string? ownerId,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_has_valid_owner_telemetry(
        ref ThirdPartyOwnerTelemetryNativeInput input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_has_journal_stamp_changed(
        byte knownExists,
        long knownLength,
        long knownWriteUtcTicks,
        byte currentExists,
        long currentLength,
        long currentWriteUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_can_replace_journal_stamp(
        byte stampKnown,
        byte oldExists,
        long oldLength,
        long oldUtcTicks,
        byte diskExists,
        long diskLength,
        long diskUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_is_journal_metadata_probe_due(
        long lastProbeUtcTicks,
        byte lastProbeKind,
        long nowUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_missing_journal_requires_fail_closed(
        byte stampKnown,
        byte previousFileExists,
        int activeOwners,
        int activeReferences);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_third_party_feedback_prune_action(
        long updatedUtcTicks,
        long nowUtcTicks,
        byte isOwned,
        byte isReferenced);

    internal static bool TryThirdPartyCpuIntervalUsage(
        double prevCpuSec,
        double currCpuSec,
        double wallSec,
        int logicalProcessors,
        out double deltaSec,
        out double allCoresPct)
    {
        deltaSec = double.NaN;
        allCoresPct = double.NaN;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_cpu_interval_usage(
                prevCpuSec, currCpuSec, wallSec, logicalProcessors,
                out double d, out double p);
            if (rc == 1)
            {
                deltaSec = d;
                allCoresPct = p;
                return true;
            }
            return rc == 0;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsUiFeedbackEligible(
        DateTime updatedUtc,
        DateTime nowUtc,
        bool isDeferredStartupVerdict,
        bool hasActiveStartupOwnerSameApp,
        out bool eligible)
    {
        eligible = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_ui_feedback_eligible(
                updatedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(isDeferredStartupVerdict ? 1 : 0),
                (byte)(hasActiveStartupOwnerSameApp ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            eligible = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldEmitPerfReport(
        DateTime reportAtUtc,
        DateTime nowUtc,
        out bool shouldEmit)
    {
        shouldEmit = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_emit_perf_report(
                reportAtUtc.Ticks, nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            shouldEmit = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldResetIdleObservation(
        bool enabled,
        bool canOptimizeNow,
        bool allowInactiveAppObservation,
        bool gameActive,
        out bool shouldReset)
    {
        shouldReset = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_reset_idle_observation(
                (byte)(enabled ? 1 : 0),
                (byte)(canOptimizeNow ? 1 : 0),
                (byte)(allowInactiveAppObservation ? 1 : 0),
                (byte)(gameActive ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            shouldReset = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsWithinActiveScanCooldown(
        bool configurationChanged,
        bool journalHealthy,
        bool enabled,
        int ownedCount,
        DateTime lastScanUtc,
        DateTime nowUtc,
        out bool withinCooldown)
    {
        withinCooldown = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_within_active_scan_cooldown(
                (byte)(configurationChanged ? 1 : 0),
                (byte)(journalHealthy ? 1 : 0),
                (byte)(enabled ? 1 : 0),
                ownedCount,
                lastScanUtc.Ticks,
                nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            withinCooldown = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyShouldKeepOwnedEntry(
        bool withinHold,
        bool trustedPreferences,
        bool noGainRollback,
        bool ownerPending,
        bool appActive,
        bool userKeepsApp,
        bool externallyRestored,
        out bool shouldKeep)
    {
        shouldKeep = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_should_keep_owned_entry(
                (byte)(withinHold ? 1 : 0),
                (byte)(trustedPreferences ? 1 : 0),
                (byte)(noGainRollback ? 1 : 0),
                (byte)(ownerPending ? 1 : 0),
                (byte)(appActive ? 1 : 0),
                (byte)(userKeepsApp ? 1 : 0),
                (byte)(externallyRestored ? 1 : 0));
            if (rc is not (0 or 1))
                return false;
            shouldKeep = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyAllowPassiveReference(
        ThirdPartyPassiveReferenceNativeInput input,
        out bool allowed)
    {
        allowed = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_allow_passive_reference(ref input);
            if (rc is not (0 or 1))
                return false;
            allowed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyClassifyRestoreReason(
        bool userKeepsApp,
        bool noGainRollback,
        bool appActive,
        bool externallyRestored,
        out string reason)
    {
        reason = "AI-off-or-hold-expired";
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_classify_restore_reason(
                (byte)(userKeepsApp ? 1 : 0),
                (byte)(noGainRollback ? 1 : 0),
                (byte)(appActive ? 1 : 0),
                (byte)(externallyRestored ? 1 : 0));
            switch (rc)
            {
                case 0: reason = "AI-off-or-hold-expired"; return true;
                case 1: reason = "user-keeps-app"; return true;
                case 2: reason = "no-measurable-resource-trend"; return true;
                case 3: reason = "app-in-use"; return true;
                case 4: reason = "external-native-override"; return true;
                default: return false;
            }
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsSameStartupSlot(
        string? sourceKind,
        bool isCurrentUser,
        int rowView,
        int ownerView,
        string? rowName,
        string? ownerName,
        string? rowRunPath,
        string? ownerRunPath,
        out bool isSame)
    {
        isSame = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_same_startup_slot(
                sourceKind,
                (byte)(isCurrentUser ? 1 : 0),
                rowView,
                ownerView,
                rowName,
                ownerName,
                rowRunPath,
                ownerRunPath);
            if (rc is not (0 or 1))
                return false;
            isSame = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyValidateStartupCommitIdentity(
        bool enabled,
        bool isCurrentUser,
        int view,
        string? runPath,
        string? name,
        string? entryId,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_validate_startup_commit_identity(
                (byte)(enabled ? 1 : 0),
                (byte)(isCurrentUser ? 1 : 0),
                view,
                runPath,
                name,
                entryId);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyValidateStartupRestoreIdentity(
        bool ownerIsStartup,
        bool ownerOriginalEnabled,
        bool entryEnabled,
        bool entryIsCurrentUser,
        int entryView,
        int ownerView,
        string? ownerRunPath,
        string? entryRunPath,
        string? ownerName,
        string? entryName,
        string? ownerCommand,
        string? entryCommand,
        string? ownerId,
        string? entryId,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_validate_startup_restore_identity(
                (byte)(ownerIsStartup ? 1 : 0),
                (byte)(ownerOriginalEnabled ? 1 : 0),
                (byte)(entryEnabled ? 1 : 0),
                (byte)(entryIsCurrentUser ? 1 : 0),
                entryView,
                ownerView,
                ownerRunPath,
                entryRunPath,
                ownerName,
                entryName,
                ownerCommand,
                entryCommand,
                ownerId,
                entryId);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyHasValidOwnerTelemetry(
        ThirdPartyOwnerTelemetryNativeInput input,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_has_valid_owner_telemetry(ref input);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyHasJournalStampChanged(
        bool knownExists,
        long knownLength,
        DateTime knownWriteUtc,
        bool currentExists,
        long currentLength,
        DateTime currentWriteUtc,
        out bool changed)
    {
        changed = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_has_journal_stamp_changed(
                (byte)(knownExists ? 1 : 0),
                knownLength,
                knownWriteUtc.Ticks,
                (byte)(currentExists ? 1 : 0),
                currentLength,
                currentWriteUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            changed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyCanReplaceJournalStamp(
        bool stampKnown,
        bool oldExists,
        long oldLength,
        DateTime oldUtc,
        bool diskExists,
        long diskLength,
        DateTime diskUtc,
        out bool canReplace)
    {
        canReplace = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_can_replace_journal_stamp(
                (byte)(stampKnown ? 1 : 0),
                (byte)(oldExists ? 1 : 0),
                oldLength,
                oldUtc.Ticks,
                (byte)(diskExists ? 1 : 0),
                diskLength,
                diskUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            canReplace = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsJournalMetadataProbeDue(
        DateTime lastProbeUtc,
        DateTime nowUtc,
        out bool isDue)
    {
        isDue = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_journal_metadata_probe_due(
                lastProbeUtc.Ticks, (byte)lastProbeUtc.Kind, nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            isDue = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyMissingJournalRequiresFailClosed(
        bool stampKnown,
        bool previousFileExists,
        int activeOwners,
        int activeReferences,
        out bool failClosed)
    {
        failClosed = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_missing_journal_requires_fail_closed(
                (byte)(stampKnown ? 1 : 0),
                (byte)(previousFileExists ? 1 : 0),
                activeOwners,
                activeReferences);
            if (rc is not (0 or 1))
                return false;
            failClosed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyFeedbackPruneAction(
        DateTime updatedUtc,
        DateTime nowUtc,
        bool isOwned,
        bool isReferenced,
        out int action)
    {
        action = ThirdPartyFeedbackPruneKeep;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_feedback_prune_action(
                updatedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(isOwned ? 1 : 0),
                (byte)(isReferenced ? 1 : 0));
            if (rc is < 0 or > 2)
                return false;
            action = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
