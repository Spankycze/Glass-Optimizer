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

internal static partial class AiThirdPartyIdlePolicy
{

    private static void CheckIdlePolicyStartupCases(DateTime now, StartupEntry genuineSpotify, StartupEntry fakeUpdater)
    {
        if (!IsFailedOffRestoreCoolingDown(false, 1,
                now.AddSeconds(-29), now) ||
            IsFailedOffRestoreCoolingDown(false, 1,
                now.AddSeconds(-30), now) ||
            IsFailedOffRestoreCoolingDown(true, 1,
                now.AddSeconds(-1), now) ||
            IsFailedOffRestoreCoolingDown(false, 0,
                now.AddSeconds(-1), now) ||
            IsFailedOffRestoreCoolingDown(false, 2,
                now.AddSeconds(1), now) ||
            IsFailedOffRestoreCoolingDown(false, 2,
                DateTime.SpecifyKind(now, DateTimeKind.Local), now) ||
            !CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(-29), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(-30), now) ||
            CanThrottleDisabledIdleTick(true, 0, 0,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 1, 0,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 1,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0, default, now) ||
            NeedsStartupInventory(false, false) ||
            !NeedsStartupInventory(false, true) ||
            !NeedsStartupInventory(true, false) ||
            NeedsStartupInventory(true, false, false) ||
            !NeedsStartupInventory(false, true, false) ||
            !NeedsStartupInventory(true, false, true) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, false, true, 0, false, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 3, false, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, true, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, false, true),
                false) ||
            !NeedsStartupInventory(
                MayIntroduceChange(true, false, true, 3, true, true),
                true) ||
            !NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, false, false),
                false) ||
            !CanSkipUnownedInventory(true, false, true, 0, 0) ||
            !CanSkipUnownedInventory(true, true, false, 0, 0) ||
            CanSkipUnownedInventory(true, true, true, 0, 0) ||
            CanSkipUnownedInventory(false, false, false, 0, 0) ||
            CanSkipUnownedInventory(true, false, true, 1, 0) ||
            CanSkipUnownedInventory(true, false, true, 0, 1) ||
            CanSkipUnownedInventory(true, true, false, 1, 0) ||
            CanSkipUnownedInventory(true, true, false, 0, 1) ||
            IsOwnedRecoveryProbeDue(0, default, now) ||
            !IsOwnedRecoveryProbeDue(1, default, now) ||
            IsOwnedRecoveryProbeDue(1, now.AddSeconds(-9), now) ||
            !IsOwnedRecoveryProbeDue(1, now.AddSeconds(-10), now) ||
            !IsOwnedRecoveryProbeDue(3, now.AddSeconds(1), now) ||
            !MayObserveReference(true, true, true) ||
            MayObserveReference(true, false, true) ||
            MayObserveReference(false, true, true) ||
            MayObserveReference(true, true, false) ||
            !CanAccumulateIdleEvidence(true, true) ||
            CanAccumulateIdleEvidence(true, false) ||
            CanAccumulateIdleEvidence(false, true) ||
            CanAccumulateIdleEvidence(false, false) ||
            !MayKeepOwnedHold("service", true, true, true, now.AddHours(-5), now) ||
            MayKeepOwnedHold("service", true, false, true, now, now) ||
            MayKeepOwnedHold("task", true, true, false, now, now) ||
            MayKeepOwnedHold("startup", false, true, true, now, now) ||
            MayKeepOwnedHold("service", true, true, true, now.AddHours(-6), now) ||
            !MayKeepOwnedHold("startup", true, true, true, now.AddHours(-7), now) ||
            !MayKeepOwnedHold("startup", true, true, true, now.AddDays(-2), now) ||
            MayKeepOwnedHold("startup", true, true, true,
                DateTime.SpecifyKind(default, DateTimeKind.Utc), now) ||
            MayKeepOwnedHold("task", true, true, true, now.AddHours(-7), now) ||
            MayKeepOwnedHold("startup", true, true, true, now.AddMinutes(1), now) ||
            MayKeepOwnedHold("startup", true, true, true,
                DateTime.SpecifyKind(now, DateTimeKind.Local), now) ||
            !MayKeepOwnedHold("startup", true, false, false, now, now) ||
            !IsContinuousObservation(now.AddMinutes(-3), now) ||
            !IsContinuousObservation(now.AddMinutes(-5), now) ||
            IsContinuousObservation(now.AddMinutes(-6), now) ||
            IsContinuousObservation(now.AddMinutes(-11), now) ||
            IsContinuousObservation(now.AddMinutes(1), now) ||
            IsContinuousObservation(default, now) ||
            !MayRetryJournalRead(default, now) ||
            MayRetryJournalRead(now.AddSeconds(-30), now) ||
            !MayRetryJournalRead(now.AddMinutes(-1), now) ||
            !MayRetryJournalRead(now.AddMinutes(1), now) ||
            !MayRestoreServiceStart(true, ServiceControllerStatus.Stopped, 3, 3) ||
            !MayRestoreServiceStart(true, ServiceControllerStatus.Stopped, 2, null) ||
            MayRestoreServiceStart(true, ServiceControllerStatus.Stopped, 4, 3) ||
            MayRestoreServiceStart(true, ServiceControllerStatus.Stopped, 2, 3) ||
            MayRestoreServiceStart(true, ServiceControllerStatus.Running, 3, 3) ||
            MayRestoreServiceStart(false, ServiceControllerStatus.Stopped, 3, 3) ||
            !BackgroundActivityService.HasExactAiInventoryScope() ||
            !BackgroundActivityService.RunAiPreferenceSnapshotSmoke() ||
            StartupManagerService.NeedsPublisherMetadata(aiInventory: true) ||
            !StartupManagerService.NeedsPublisherMetadata(aiInventory: false) ||
            BackgroundProcessSnapshotService.ShouldReadResourceCounters(true) ||
            !BackgroundProcessSnapshotService.ShouldReadResourceCounters(false) ||
            MaySampleStoppedHelper(ServiceControllerStatus.Running) ||
            MaySampleStoppedHelper(ServiceControllerStatus.Paused) ||
            MaySampleStoppedHelper(null) ||
            !MaySampleStoppedHelper(ServiceControllerStatus.Stopped) ||
            !MayTouchApp(new UserFeatureProfile(Array.Empty<string>(), now), "spotify") ||
            MayTouchApp(new UserFeatureProfile(new[] { "bg:spotify:keep" }, now), "spotify") ||
            MayTouchApp(new UserFeatureProfile(Array.Empty<string>(), now)
                { IsUntrusted = true }, "spotify") ||
            MayTouchApp(new UserFeatureProfile(Array.Empty<string>(), now), "") ||
            !CanManageStartup("spotify", genuineSpotify) ||
            CanManageStartup("spotify", fakeUpdater) ||
            CanManageStartup("spotify", genuineSpotify with { Name = "Spotify updater" }) ||
            CanManageStartup("spotify", genuineSpotify with
                { RunPath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce" }) ||
            CanManageStartup("spotify", genuineSpotify with
                { Hive = Microsoft.Win32.RegistryHive.LocalMachine }) ||
            CanManageStartup("spotify", genuineSpotify with { Enabled = false }) ||
            !AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(genuineSpotify) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Command = null! }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Command = "  " }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { View = Microsoft.Win32.RegistryView.Default }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Id = null! }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Id = "" }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Id = "startup|foreign" }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Name = "Foreign" }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { View = Microsoft.Win32.RegistryView.Registry32 }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(
                genuineSpotify with { Enabled = false }) ||
            AiThirdPartyIdleAutomationService.CanCommitOwnedStartup(null) ||
            CanManageStartup("spotify", genuineSpotify with
                { FilePath = "Spotify.exe" }) ||
            CanManageStartup("discord", genuineSpotify))
            throw new InvalidOperationException("AI third-party startup/task identity regressed.");
    }

    private static void CheckIdlePolicyDecisionCases(DateTime now)
    {
        if (!MayIntroduceChange(true, true, false, 0, false, false) ||
            !MayIntroduceChange(true, true, false, 2, false, false) ||
            MayIntroduceChange(true, true, false, 3, false, false) ||
            MayIntroduceChange(true, true, true, 0, false, false) ||
            MayIntroduceChange(true, false, false, 0, false, false) ||
            MayIntroduceChange(false, true, false, 0, false, false) ||
            MayIntroduceChange(true, true, false, 0, true, false) ||
            MayIntroduceChange(true, true, false, 0, false, true) ||
            !OwnedPresenceRequiresRestore(false, false) ||
            !OwnedPresenceRequiresRestore(false, true) ||
            !OwnedPresenceRequiresRestore(true, true) ||
            OwnedPresenceRequiresRestore(true, false) ||
            // Late CPU/game/disk quiet-evidence loss must deny the LAST
            // prewrite gate for each of the three optional native lanes.
            !AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(), "startup", true) ||
            !AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(), "service", true) ||
            !AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(), "task", true) ||
            AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(), "startup", false) ||
            AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(ServicesEnabled: false), "service", true) ||
            AiThirdPartyIdleAutomationService.MayMakeNewIdleNativeWrite(
                new AiSystemRuntimeConfig(ScheduledTasksEnabled: false), "task", true) ||
            CanReduce(TimeSpan.FromHours(5), BackgroundAppPreference.Keep, false, false, true) ||
            CanReduce(TimeSpan.FromHours(5), BackgroundAppPreference.Unknown, true, false, true) ||
            CanReduce(TimeSpan.FromHours(5), BackgroundAppPreference.Unknown, false, true, true) ||
            CanReduce(TimeSpan.FromHours(5), BackgroundAppPreference.Unknown, false, false, false) ||
            CanReduce(TimeSpan.FromMinutes(59), BackgroundAppPreference.Unknown, false, false, true) ||
            !CanReduce(TimeSpan.FromMinutes(60), BackgroundAppPreference.Unknown, false, false, true) ||
            !CanReduce(TimeSpan.FromMinutes(20), BackgroundAppPreference.Unused, false, false, true) ||
             !AppKeys.Contains("spotify", StringComparer.OrdinalIgnoreCase) ||
             Services.Length != 0 || Tasks.Length != 0 ||
            AppKeys.Contains("chrome", StringComparer.OrdinalIgnoreCase) ||
            Services.Any(x => x.Name.Contains("update", StringComparison.OrdinalIgnoreCase)) ||
            Tasks.Any(x => x.Prefix.Contains("Update", StringComparison.OrdinalIgnoreCase)) ||
            HasObservedPositiveTrend(8, 8000, 5, 8200, 2) ||
            !HasObservedPositiveTrend(8, 8000, 6.5, 7990, 3) ||
            !HasObservedPositiveTrend(8, 8000, 8.2, 8130, 3) ||
            HasObservedPositiveTrend(8, 8000, 8, 8000, 3) ||
            HasObservedPositiveTrend(double.NaN, 8000, 2, 9000, 3) ||
            HasObservedPositiveTrend(8, 8000, 6, 7000, 3) ||
            !IsComparableObservedWindow(3, 4, 5.2, 8190, 8220) ||
            !IsComparablePreStopWindow(3, 4, 5.2, 8190, 8220) ||
            IsComparablePreStopWindow(2, 4, 5.2, 8190, 8220) ||
            IsComparablePreStopWindow(3, 4, 6, 8190, 8220) ||
            IsComparablePreStopWindow(3, 4, 5.2, 8100, 8300) ||
            !RunStartupExecutableAllocationParitySmoke() ||
            !AiThirdPartyIdleAutomationService.RunStartupRestoreSlotCollision166Smoke() ||
            !AiThirdPartyIdleAutomationService.RunStartupExternalResolution168Smoke() ||
            !AiThirdPartyIdleAutomationService.RunStartupRegistryRace180Smoke() ||
            !AiThirdPartyIdleAutomationService.RunStartupRegistryAdmission181Smoke() ||
            !TaskSchedulerService.RunTaskMutationSafety187Smoke() ||
            !TaskSchedulerComService.RunTaskRollbackOwnership188Smoke() ||
            !TaskSchedulerService.RunTaskBatchConflict189Smoke() ||
            !TaskSchedulerComService.RunTaskMissingVsUnreadable190Smoke() ||
            !PowerPlanGuardService.RunOwnedGuardTask191Smoke() ||
            !PerformanceProfilesService.RunDuplicatePowerPlanPreflight203Smoke() ||
            !PerformanceProfilesService.RunPerformanceApplyPreflight204Smoke() ||
            !PerformanceProfilesService.RunPerformanceGuardCommit205Smoke() ||
            !AiThirdPartyIdleAutomationService.RunOwnedJournalValidationParitySmoke() ||
            !AiThirdPartyIdleAutomationService.RunUtf8JournalWriteParitySmoke() ||
            !AiThirdPartyIdleAutomationService.RunBoundedJournalByteSliceSmoke() ||
            !AiThirdPartyIdleAutomationService.RunFeedbackTopThreeParitySmoke() ||
            !AiThirdPartyIdleAutomationService.RunFailedJournalWriteSmoke() ||
            !AiThirdPartyIdleAutomationService.RunPhaseTimingSmoke() ||
            !AiThirdPartyIdleAutomationService.RunTelemetryCultureSmoke() ||
            !HasMatchedAbaTrend(8, 8000, 6.4, 8120, 8.1, 8020, 3,
                7.9, 8.2, 8000, 8030) ||
            HasMatchedAbaTrend(8, 8000, 6.4, 8120, 5, 8020, 3,
                4.9, 5.2, 8000, 8030) ||
            HasMatchedAbaTrend(8, 8000, 6.4, 8120, 8.1, 8300, 3,
                7.9, 8.2, 8280, 8320) ||
            HasMatchedAbaTrend(8, 8000, 6.4, 8120, 8.1, 8020, 2,
                7.9, 8.2, 8000, 8030) ||
            !DescribeFeedback("aba-inconclusive", 1, null, null).Contains("neúplné") ||
            !DescribeFeedback("aba-matched-system-trend", 3, 1.3, 120).Contains("A/B/A") ||
            IsComparableObservedWindow(2, 4, 5.2, 8190, 8220) ||
            IsComparableObservedWindow(3, 4, 6.1, 8190, 8220) ||
            IsComparableObservedWindow(3, 4, 5.2, 8000, 8200) ||
            IsComparableObservedWindow(3, 4, double.NaN, 8190, 8220) ||
            !DescribeFeedback("positive-system-trend", 3, 1.2, 140)
                .Contains("příčina nepotvrzena") ||
            !DescribeFeedback("no-observed-gain", 3, -0.2, 0).Contains("24 h") ||
            !DescribeFeedback("inconclusive", 2, null, null).Contains("odklad 4 h") ||
            DescribeFeedback("deferred-until-next-startup", 0, null, null)
                .Contains("pozorovaný trend") ||
            MayAcceptFeedbackSample(now.AddMinutes(-1), default, now, now) ||
            MayAcceptFeedbackSample(now.AddMinutes(-5), now.AddSeconds(-30), now, now) ||
            !MayAcceptFeedbackSample(now.AddMinutes(-5), now.AddMinutes(-2), now, now) ||
            MayAcceptFeedbackSample(now.AddMinutes(-5), default, now.AddMinutes(-2), now))
            throw new InvalidOperationException("AI app inactivity decision regressed.");
    }
}

