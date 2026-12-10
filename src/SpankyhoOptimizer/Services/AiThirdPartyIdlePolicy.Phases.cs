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
        CheckIdlePolicyStartupCasesPart1(now, genuineSpotify, fakeUpdater);
        CheckIdlePolicyStartupCasesPart2(now, genuineSpotify, fakeUpdater);
        CheckIdlePolicyStartupCasesPart3(now, genuineSpotify, fakeUpdater);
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

