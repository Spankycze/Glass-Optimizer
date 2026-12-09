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
}
