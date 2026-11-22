using System;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    // ABI 0x000D1300. No managed decision fallback: admissions fail closed,
    // while unknown ownership/presence keeps recovery and journal reads alive.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_third_party_startup(
        [MarshalAs(UnmanagedType.LPWStr)] string? app, uint appLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength,
        in char executable, uint executableLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? source, uint sourceLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath, uint runPathLength,
        byte enabled, byte canToggle, byte currentUser, byte fullyQualified);

    internal static bool ThirdPartyCanManageStartup(string? canonicalApp, StartupEntry entry,
        ReadOnlySpan<char> executable, bool fullyQualified)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            return spanky_ai_third_party_startup(canonicalApp, (uint)(canonicalApp?.Length ?? 0),
                entry.Name, (uint)(entry.Name?.Length ?? 0), in MemoryMarshal.GetReference(executable), (uint)executable.Length,
                entry.SourceKind, (uint)(entry.SourceKind?.Length ?? 0), entry.RunPath, (uint)(entry.RunPath?.Length ?? 0),
                (byte)(entry.Enabled ? 1 : 0), (byte)(entry.CanToggle ? 1 : 0),
                (byte)(entry.Hive == Microsoft.Win32.RegistryHive.CurrentUser ? 1 : 0),
                (byte)(fullyQualified ? 1 : 0)) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_touch(byte untrusted, byte featuresPresent,
        [MarshalAs(UnmanagedType.LPWStr)] string? app, uint appLength);

    internal static bool ThirdPartyMayTouchApp(UserFeatureProfile profile, string? app)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_touch((byte)(profile.IsUntrusted ? 1 : 0),
            (byte)(profile.KeepFeatures != null ? 1 : 0), app, (uint)(app?.Length ?? 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_keep_hold(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, uint kindLength,
        byte enabled, byte servicesEnabled, byte tasksEnabled, long applied, byte appliedKind, long now);

    internal static bool ThirdPartyMayKeepOwnedHold(string? kind, bool enabled, bool servicesEnabled,
        bool tasksEnabled, DateTime applied, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_keep_hold(kind, (uint)(kind?.Length ?? 0),
            (byte)(enabled ? 1 : 0), (byte)(servicesEnabled ? 1 : 0), (byte)(tasksEnabled ? 1 : 0),
            applied.Ticks, (byte)applied.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_continuous(long previous, byte previousKind, long now);

    internal static bool ThirdPartyIsContinuousObservation(DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_continuous(previous.Ticks, (byte)previous.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_recovery_due(int ownedCount, long previous, byte previousKind, long now);

    internal static bool ThirdPartyIsOwnedRecoveryProbeDue(int ownedCount, DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_third_party_recovery_due(ownedCount, previous.Ticks, (byte)previous.Kind, now.Ticks) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_accumulate(byte enabled, byte trusted);

    internal static bool ThirdPartyCanAccumulateIdleEvidence(bool enabled, bool trusted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_accumulate((byte)(enabled ? 1 : 0), (byte)(trusted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_observe_reference(byte enabled, byte services, byte trusted);

    internal static bool ThirdPartyMayObserveReference(bool enabled, bool services, bool trusted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_observe_reference((byte)(enabled ? 1 : 0), (byte)(services ? 1 : 0), (byte)(trusted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_throttle_disabled(byte enabled, int ownedCount,
        int referenceCount, long previous, byte previousKind, long now);

    internal static bool ThirdPartyCanThrottleDisabledIdleTick(bool enabled, int ownedCount,
        int referenceCount, DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_throttle_disabled((byte)(enabled ? 1 : 0), ownedCount,
            referenceCount, previous.Ticks, (byte)previous.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_needs_startup(byte canIntroduce, byte ownsStartup, byte trusted);

    internal static bool ThirdPartyNeedsStartupInventory(bool canIntroduce, bool ownsStartup, bool trusted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_third_party_needs_startup((byte)(canIntroduce ? 1 : 0), (byte)(ownsStartup ? 1 : 0), (byte)(trusted ? 1 : 0)) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_skip_unowned(byte enabled, byte canIntroduce,
        byte trusted, int ownedCount, int referenceCount);

    internal static bool ThirdPartyCanSkipUnownedInventory(bool enabled, bool canIntroduce,
        bool trusted, int ownedCount, int referenceCount)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_skip_unowned((byte)(enabled ? 1 : 0), (byte)(canIntroduce ? 1 : 0),
            (byte)(trusted ? 1 : 0), ownedCount, referenceCount) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_restore_service(byte originallyRunning,
        int liveStatus, int liveMode, byte recordedModePresent, int recordedMode);

    internal static bool ThirdPartyMayRestoreServiceStart(bool originallyRunning,
        ServiceControllerStatus liveStatus, int liveMode, int? recordedMode)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_restore_service((byte)(originallyRunning ? 1 : 0),
            (int)liveStatus, liveMode, (byte)(recordedMode.HasValue ? 1 : 0), recordedMode.GetValueOrDefault()) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_restore_cooling_down(byte enabled,
        int ownedCount, long previous, byte previousKind, long now);

    internal static bool ThirdPartyIsFailedOffRestoreCoolingDown(bool enabled, int ownedCount, DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_restore_cooling_down((byte)(enabled ? 1 : 0), ownedCount,
            previous.Ticks, (byte)previous.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_introduce(byte enabled, byte quiet,
        byte game, int managedCount, byte measuringService, byte pendingReference);

    internal static bool ThirdPartyMayIntroduceChange(bool enabled, bool quiet, bool game,
        int managedCount, bool measuringService, bool pendingReference)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_introduce((byte)(enabled ? 1 : 0), (byte)(quiet ? 1 : 0),
            (byte)(game ? 1 : 0), managedCount, (byte)(measuringService ? 1 : 0), (byte)(pendingReference ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_presence_restore(byte known, byte running);

    internal static bool ThirdPartyOwnedPresenceRequiresRestore(bool known, bool running)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_third_party_presence_restore((byte)(known ? 1 : 0), (byte)(running ? 1 : 0)) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_retry_journal(long previous, byte previousKind, long now);

    internal static bool ThirdPartyMayRetryJournalRead(DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_third_party_retry_journal(previous.Ticks, (byte)previous.Kind, now.Ticks) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_sample_stopped(byte present, int status);

    internal static bool ThirdPartyMaySampleStoppedHelper(ServiceControllerStatus? status)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_sample_stopped((byte)(status.HasValue ? 1 : 0), (int)status.GetValueOrDefault()) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_reduce(long absent, int preference, byte running, byte game, byte quiet);

    internal static bool ThirdPartyCanReduce(TimeSpan absent, BackgroundAppPreference preference, bool running, bool game, bool quiet)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_reduce(absent.Ticks, (int)preference,
            (byte)(running ? 1 : 0), (byte)(game ? 1 : 0), (byte)(quiet ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_accept_sample(long applied, long lastSample,
        long telemetry, byte telemetryKind, long now, byte nowKind);

    internal static bool ThirdPartyMayAcceptFeedbackSample(DateTime applied, DateTime lastSample, DateTime telemetry, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_accept_sample(applied.Ticks, lastSample.Ticks,
            telemetry.Ticks, (byte)telemetry.Kind, now.Ticks, (byte)now.Kind) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_comparable(int samples, double minCpu, double maxCpu, double minRam, double maxRam);

    internal static bool ThirdPartyIsComparableObservedWindow(int samples, double? minCpu, double? maxCpu, double? minRam, double? maxRam)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_comparable(samples, minCpu ?? double.NaN, maxCpu ?? double.NaN,
            minRam ?? double.NaN, maxRam ?? double.NaN) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_positive_trend(double baselineCpu, double baselineRam,
        double candidateCpu, double candidateRam, int samples);

    internal static bool ThirdPartyHasObservedPositiveTrend(double baselineCpu, double baselineRam,
        double candidateCpu, double candidateRam, int samples)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_positive_trend(baselineCpu, baselineRam, candidateCpu, candidateRam, samples) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_matched_aba(double baselineCpu, double baselineRam,
        double candidateCpu, double candidateRam, double referenceCpu, double referenceRam, int referenceSamples,
        double refMinCpu, double refMaxCpu, double refMinRam, double refMaxRam);

    internal static bool ThirdPartyHasMatchedAbaTrend(double baselineCpu, double baselineRam,
        double candidateCpu, double candidateRam, double referenceCpu, double referenceRam, int referenceSamples,
        double? refMinCpu, double? refMaxCpu, double? refMinRam, double? refMaxRam)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_matched_aba(baselineCpu, baselineRam, candidateCpu, candidateRam,
            referenceCpu, referenceRam, referenceSamples, refMinCpu ?? double.NaN, refMaxCpu ?? double.NaN,
            refMinRam ?? double.NaN, refMaxRam ?? double.NaN) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
