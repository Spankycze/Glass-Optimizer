using System;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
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
