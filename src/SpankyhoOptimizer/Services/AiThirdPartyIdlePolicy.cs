using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// AI manages *idle applications* rather than indiscriminately disabling
// Windows services. One observation pass per minute, one change per pass.
// Never kills a process, edits driver/service Start types or disables an updater.
// Ownership is durable; actual program use, AI-off or failed recovery brings
// the original state back. No restart/install needed.
internal sealed record AiThirdPartyFeedbackView(
    string Kind, string Id, string AppKey, DateTime UpdatedUtc,
    string Verdict, string Detail);

internal static partial class AiThirdPartyIdlePolicy
{
    internal static readonly string[] AppKeys =
    {
        "discord", "teams", "spotify", "slack", "zoom"
    };

    internal static readonly (string App, string Name)[] Services = Array.Empty<(string App, string Name)>();

    internal static readonly (string App, string Prefix)[] Tasks = Array.Empty<(string App, string Prefix)>();

    private static readonly string[] UnsafeStartupLabels =
    {
        "updater", "update service", "anti-cheat", "anticheat",
        "security", "defender", "gearlink", "armoury", "firmware"
    };

    // The Background Activity UI deliberately uses broad textual search.
    // Automatic Windows writes need stronger executable identity instead:
    // never disable RunOnce, helpers, updaters, security or peripheral agents
    // merely because their publisher/path contains "Steam", "Teams", etc.
    internal static bool CanManageStartup(string app, StartupEntry entry)
    {
        // Windows path parsing and the existing canonical-key index are the
        // acquisition boundary. All admission/identity/veto decisions are native.
        ReadOnlySpan<char> executable = Path.GetFileName(entry.FilePath.AsSpan());
        bool fullyQualified = entry.FilePath is not null && Path.IsPathFullyQualified(entry.FilePath);
        return RustNativeCore.ThirdPartyCanManageStartup(
            BackgroundActivityService.GetAiCanonicalManagedKey(app), entry, executable, fullyQualified);
    }

    // Legacy oracle is intentionally confined to this in-memory smoke.
    // It compares the old string-lowering/path-filename implementation
    // against the new zero-copy span + shared canonical-name index for
    // every approved executable and denied updater/security variant.
    internal static bool RunStartupExecutableAllocationParitySmoke()
    {
        static bool Old(string app, StartupEntry entry)
        {
            if (!entry.Enabled || !entry.CanToggle ||
                !entry.SourceKind.Equals("Registry", StringComparison.OrdinalIgnoreCase) ||
                entry.Hive != Microsoft.Win32.RegistryHive.CurrentUser ||
                !entry.RunPath.Equals(
                    @"Software\Microsoft\Windows\CurrentVersion\Run",
                    StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(entry.FilePath))
                return false;
            string executable = Path.GetFileName(entry.FilePath);
            if (string.IsNullOrWhiteSpace(executable) ||
                !Path.IsPathFullyQualified(entry.FilePath))
                return false;
            bool recognized = app.ToLowerInvariant() switch
            {
                "discord" => executable.Equals("discord.exe", StringComparison.OrdinalIgnoreCase),
                "teams" => executable.Equals("ms-teams.exe", StringComparison.OrdinalIgnoreCase) ||
                           executable.Equals("Teams.exe", StringComparison.OrdinalIgnoreCase),
                "spotify" => executable.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase),
                "slack" => executable.Equals("slack.exe", StringComparison.OrdinalIgnoreCase),
                "zoom" => executable.Equals("Zoom.exe", StringComparison.OrdinalIgnoreCase) ||
                          executable.Equals("ZoomWorkplace.exe", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
            if (!recognized) return false;
            foreach (string unsafeName in UnsafeStartupLabels)
                if (entry.Name.Contains(unsafeName, StringComparison.OrdinalIgnoreCase))
                    return false;
            return true;
        }
        var files = new[]
        {
            "discord.exe", "ms-teams.exe", "Teams.exe", "Spotify.exe", "slack.exe",
            "Zoom.exe", "ZoomWorkplace.exe", "Update.exe", "Defender.exe"
        };
        var appNames = new List<string>(AppKeys.Length * 2 + 5);
        foreach (string app in AppKeys)
        {
            appNames.Add(app);
            appNames.Add(app.ToUpperInvariant());
            if (!string.Equals(BackgroundActivityService.GetAiCanonicalManagedKey(app),
                    app, StringComparison.Ordinal) ||
                !string.Equals(BackgroundActivityService.GetAiCanonicalManagedKey(
                    app.ToUpperInvariant()), app, StringComparison.Ordinal))
                return false;
        }
        appNames.AddRange(new[] { "windows", "unknown" });
        if (BackgroundActivityService.GetAiCanonicalManagedKey("windows") != null)
            return false;
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        foreach (string app in appNames)
        foreach (string file in files)
        {
            var entry = new StartupEntry("fixture", "Fixture",
                @"C:\Apps\" + file,
                Microsoft.Win32.RegistryHive.CurrentUser, run, true,
                "Fixture", @"C:\Apps\" + file);
            foreach (StartupEntry row in new[]
            {
                entry, entry with { Name = "Fixture GearLink" },
                entry with { Name = "Fixture updater" },
                entry with { Name = "Fixture security" },
                entry with { FilePath = "relative\\" + file },
                entry with { RunPath = run + "Once" },
                entry with { Hive = Microsoft.Win32.RegistryHive.LocalMachine },
                entry with { SourceKind = "TaskScheduler" },
                entry with { Enabled = false }, entry with { CanToggle = false },
                entry with { FilePath = @"C:\Apps\UPDATER\Update.exe" },
                entry with { FilePath = @"C:\Apps\" + file.ToUpperInvariant() }
            })
                if (CanManageStartup(app, row) != Old(app, row))
                    return false;
        }
        return true;
    }

    // A user's explicit Keep choice must prevail even if changed between
    // discovery and the final native operation. Corrupt/untrusted preferences
    // must never authorize a new automatic resource change.
    internal static bool MayTouchApp(UserFeatureProfile profile, string app) =>
        RustNativeCore.ThirdPartyMayTouchApp(profile, app) &&
        !profile.Keeps("bg:" + app + ":keep");

    // Background service/task changes remain bounded trials. An optional
    // HKCU startup opt-out instead protects the NEXT login; undoing it after
    // six hours of continued absence would silently cancel the optimization
    // before a reboot. Keep an owned startup entry until actual app use,
    // user KEEP, AI-off, external override or failed journal validation.
    // Still reject invalid/future timestamps and retain native read-back.
    internal static bool MayKeepOwnedHold(
        string kind, bool enabled, bool servicesEnabled, bool tasksEnabled,
        DateTime appliedUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyMayKeepOwnedHold(kind, enabled, servicesEnabled,
            tasksEnabled, appliedUtc, nowUtc);

    // The normal idle inventory cadence is three minutes. Do not count a
    // longer-than-five-minute blind spot (sleep, host stall or scheduler gap)
    // as continuous evidence that a program was never launched. Leave a
    // two-minute scheduling margin so normal scans retain their credit.
    internal static bool IsContinuousObservation(
        DateTime previousUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyIsContinuousObservation(previousUtc, nowUtc);

    // Native process probes are cheap only when narrowly targeted and
    // throttled. No extra timer or process is created; the existing host
    // tick triggers recovery earlier than the full one-minute inventory.
    internal static bool IsOwnedRecoveryProbeDue(
        int ownedCount, DateTime lastProbeUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyIsOwnedRecoveryProbeDue(ownedCount, lastProbeUtc, nowUtc);

    // A corrupt, unreadable or untrusted preference snapshot must never
    // provide time credit toward an automatic disable after profile repair.
    // Existing owned resources are still independently restored as needed.
    internal static bool CanAccumulateIdleEvidence(
        bool aiEnabled, bool trustedPreferences) =>
        RustNativeCore.ThirdPartyCanAccumulateIdleEvidence(aiEnabled, trustedPreferences);

    internal static bool MayObserveReference(
        bool aiEnabled, bool servicesEnabled, bool trustedPreferences) =>
        RustNativeCore.ThirdPartyMayObserveReference(aiEnabled, servicesEnabled, trustedPreferences);

    // When AI is already off and its journal has no outstanding resources,
    // avoid repeatedly locking the journal and enumerating Windows startup
    // processes on every FanAgent tick. Cross-host journal state is still
    // re-read every 30 seconds, and config changes bypass this throttle.
    internal static bool CanThrottleDisabledIdleTick(
        bool enabled, int ownedCount, int referenceCount,
        DateTime lastSuccessfulScanUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyCanThrottleDisabledIdleTick(enabled, ownedCount,
            referenceCount, lastSuccessfulScanUtc, nowUtc);

    // Native HKCU Run inventory is necessary for restoration of ANY owned
    // startup entry; otherwise read it only when AI is actually allowed to
    // introduce a new change. AI enabled alone is not sufficient when the
    // game is active, the system is busy or the ownership cap is reached.
    internal static bool NeedsStartupInventory(
        bool canIntroduceNewChange, bool ownsStartup,
        bool trustedPreferences = true) =>
        RustNativeCore.ThirdPartyNeedsStartupInventory(canIntroduceNewChange, ownsStartup, trustedPreferences);

    // With neither an owned resource nor a passive A2 reference, a cycle
    // cannot perform useful work when current conditions or user preferences
    // prohibit ALL new changes. Read the shared journal first, then skip
    // native inventories and discard old idle evidence. Never bypass owner
    // recovery or the reference measurement.
    internal static bool CanSkipUnownedInventory(
        bool enabled, bool canIntroduceNewChange, bool trustedPreferences,
        int ownedCount, int referenceCount) =>
        RustNativeCore.ThirdPartyCanSkipUnownedInventory(enabled, canIntroduceNewChange,
            trustedPreferences, ownedCount, referenceCount);

    // Firefox's separate process enumeration is useful only for restoring
    // an already-owned browser task or evaluating a new optional task.
    // Keep the prewrite process recheck before each actual task mutation.
    internal static bool MayRestoreServiceStart(
        bool originallyRunning, ServiceControllerStatus liveStatus,
        int liveMode, int? recordedMode) =>
        RustNativeCore.ThirdPartyMayRestoreServiceStart(originallyRunning, liveStatus, liveMode, recordedMode);

    // On AI-off recovery, an owned entry may be missing/locked or have
    // changed outside the app. Failed retries must not enumerate services
    // and HKCU startup on every FanAgent 5-second tick indefinitely.
    // New config decisions or a changed shared journal bypass this cooldown.
    internal static bool IsFailedOffRestoreCoolingDown(
        bool enabled, int ownedCount, DateTime lastFailedUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyIsFailedOffRestoreCoolingDown(enabled, ownedCount, lastFailedUtc, nowUtc);

    // Do not overlap a measured service experiment with other new writes.
    // Deferred startup/task actions cannot produce an immediate CPU delta.
    internal static bool MayIntroduceChange(
        bool enabled, bool quietWindow, bool gameActive,
        int managedCount, bool measuringService, bool pendingReference) =>
        RustNativeCore.ThirdPartyMayIntroduceChange(enabled, quietWindow, gameActive,
            managedCount, measuringService, pendingReference);

    internal static bool HasAnyRunningProcess(params string[] names)
    {
        var requested = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        if (requested.Count == 0) return false;

        // Unknown visibility must never be treated as proof that an app is
        // idle. Use one NativeCore snapshot for the complete name set.
        IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>?
            snapshot = RustNativeCore.TryGetNamedProcessAggregate(requested, includeCounters: false);
        return snapshot is null || snapshot.Count != 0;
    }

    // A partial process inventory is NOT proof that an AI-managed app is idle.
    // Prefer restoring a previously disabled optional resource over extending
    // its hold when process visibility is unknown. Only trusted, present rows
    // with zero processes can justify keeping the temporary hold.
    internal static bool OwnedPresenceRequiresRestore(bool known, bool running) =>
        RustNativeCore.ThirdPartyOwnedPresenceRequiresRestore(known, running);

    // Persisted journal may be unreadable for one cycle (sharing violation
    // during security scanning). Fail closed for that cycle, retry under
    // the lease next time, and never silently treat an unknown journal as
    // empty ownership.
    internal static bool MayRetryJournalRead(DateTime lastFailureUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyMayRetryJournalRead(lastFailureUtc, nowUtc);

    // Never award CPU/RAM feedback from a helper which was externally
    // restarted after the write. This would credit a non-existent B phase.
    internal static bool MaySampleStoppedHelper(ServiceControllerStatus? status) =>
        RustNativeCore.ThirdPartyMaySampleStoppedHelper(status);

    internal static bool CanReduce(
        TimeSpan observedAbsent, BackgroundAppPreference preference,
        bool appIsRunning, bool gameActive, bool quietWindow) =>
        RustNativeCore.ThirdPartyCanReduce(observedAbsent, preference, appIsRunning, gameActive, quietWindow);

    // Require three *pre-stop* quiet samples as well. A single elevated CPU
    // baseline can otherwise fabricate an apparent savings even if the
    // post-stop window is internally stable.
    internal static bool IsComparablePreStopWindow(
        int samples, double minCpu, double maxCpu,
        double minAvailableRamMiB, double maxAvailableRamMiB) =>
        IsComparableObservedWindow(samples, minCpu, maxCpu,
            minAvailableRamMiB, maxAvailableRamMiB);

    // These samples are a system-wide correlation signal, NOT a causal
    // A/B/A proof; never present it as confirmed per-app FPS or RAM savings.
    internal static bool MayAcceptFeedbackSample(
        DateTime appliedUtc, DateTime lastSampleUtc,
        DateTime telemetryUtc, DateTime nowUtc) =>
        RustNativeCore.ThirdPartyMayAcceptFeedbackSample(appliedUtc, lastSampleUtc, telemetryUtc, nowUtc);

    // A quiet three-sample window must ALSO be internally stable. A single
    // background spike can fabricate a large mean CPU/RAM improvement when
    // compared with one pre-stop reading; classify that as inconclusive.
    internal static bool IsComparableObservedWindow(
        int samples, double? minCpu, double? maxCpu,
        double? minAvailableRamMiB, double? maxAvailableRamMiB) =>
        RustNativeCore.ThirdPartyIsComparableObservedWindow(samples, minCpu, maxCpu,
            minAvailableRamMiB, maxAvailableRamMiB);

    // Passive A/B/A confirmation: baseline A1 -> quiet candidate B ->
    // naturally restored reference A2. This compares actual phases but
    // remains system-wide evidence, not an isolated per-service causal proof.
    internal static bool HasMatchedAbaTrend(
        double baselineCpu, double baselineRamMiB,
        double candidateCpu, double candidateRamMiB,
        double referenceCpu, double referenceRamMiB,
        int referenceSamples, double? refMinCpu, double? refMaxCpu,
        double? refMinRam, double? refMaxRam) =>
        RustNativeCore.ThirdPartyHasMatchedAbaTrend(baselineCpu, baselineRamMiB,
            candidateCpu, candidateRamMiB, referenceCpu, referenceRamMiB,
            referenceSamples, refMinCpu, refMaxCpu, refMinRam, refMaxRam);

}
