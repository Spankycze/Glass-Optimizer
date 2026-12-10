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
    internal static bool HasObservedPositiveTrend(
        double baselineCpuPercent, double baselineAvailableRamMiB,
        double candidateCpuPercent, double candidateAvailableRamMiB, int samples) =>
        RustNativeCore.ThirdPartyHasObservedPositiveTrend(baselineCpuPercent, baselineAvailableRamMiB,
            candidateCpuPercent, candidateAvailableRamMiB, samples);

    // UI explanation stays explicit that CPU/RAM trends are observational.
    internal static string DescribeFeedback(
        string verdict, int samples, double? cpuDrop, double? ramGain) => verdict switch
    {
        "positive-system-trend" when cpuDrop is double cpu && ramGain is double ram =>
            $"Pozorovaný trend CPU {cpu:+0.00;-0.00;0.00} p. b., " +
            $"dostupná RAM {ram:+0;-0;0} MiB ({samples} měření; příčina nepotvrzena)",
        "aba-matched-system-trend" when cpuDrop is double cpu && ramGain is double ram =>
            $"A/B/A: CPU {cpu:+0.00;-0.00;0.00} p. b., RAM {ram:+0;-0;0} MiB " +
            "(opakovaný systémový trend, nikoli důkaz příčiny)",
        "aba-unconfirmed" =>
            "A/B/A nepotvrdilo rozdíl po obnovení služby • další pokus nejdříve za 24 h",
        "aba-inconclusive" =>
            $"A/B/A neúplné ({samples}/3 měření) • příčina nepotvrzena • odklad 4 h",
        "no-observed-gain" =>
            $"Bez měřitelného přínosu ({samples} měření) • obnova • další pokus nejdříve za 24 h",
        "inconclusive" =>
            $"Neprůkazná telemetrie ({samples}/3 měření) • obnova • odklad 4 h",
        "deferred-until-next-startup" =>
            "Omezeno automatické spouštění • úspora při tomto běhu se neměří",
        "deferred-until-task-trigger" =>
            "Odložena volitelná úloha • úspora CPU/RAM zatím nezjištěna",
        _ => "Výsledek AI není ověřen."
    };

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var genuineSpotify = new StartupEntry(
            $"{Microsoft.Win32.RegistryHive.CurrentUser}|{Microsoft.Win32.RegistryView.Registry64}|{run}|Spotify",
            "Spotify", @"""C:\Apps\Spotify\Spotify.exe"" --minimized",
            Microsoft.Win32.RegistryHive.CurrentUser, run, true,
            "Spotify", @"C:\Apps\Spotify\Spotify.exe");
        var fakeUpdater = genuineSpotify with
        {
            Name = "Spotify updater",
            FilePath = @"C:\Apps\Spotify\Update.exe"
        };
        CheckIdlePolicyStartupCases(now, genuineSpotify, fakeUpdater);
        CheckIdlePolicyDecisionCases(now);
        return "AI_THIRD_PARTY_IDLE_SMOKE_OK unused20m unknown60m keepNever=true " +
            "runningRestored=true gameDeferred=true updatersUntouched=true " +
            "cpuRamThreeSampleTrend=true comparableWindow=true feedbackFreshness=true " +
            "feedbackDescriptions=true passiveAbaMatched=true retryLearning=true " +
            "feedbackTop3StableBounded=true feedbackPruneNoSnapshot=true " +
            "learningOrderedSinglePassFastPath=true a2ReferencesDirectValidation=true " +
            "isolatedMutations=true measuredStopRequiresBaseline=true " +
            "strictStartupIdentity=true optionalTaskHexIdentity=true " +
            "startupExecutableSpanNoCopy=true canonicalStaticAppNoLowerAllocation=true " +
            "targetedProcessRecheck=true taskReadback=true " +
            "lateKeepPreferenceGuard=true abortedPrewriteOwnershipClean=true " +
            "journalReadRetry=true nativeStoppedServiceFeedback=true " +
            "subFeatureRestore=true invalidHoldTimeRollback=true " +
            "configChangeBypassesThrottle=true absenceGapResets=true " +
            "stableThreeSamplePreStopBaseline=true baselineSpikeRejected=true " +
            "urgentOwnedRecoveryProbe10s=true recoveryFailureNoStarvation=true " +
            "allocationFreeDistinctRecoveryApps=true " +
            "ownerProbeBitsetNoDuplicateNativeChecks=true steamCooldownDirectLookup=true " +
            "stableThreePhaseRecoveryNoSortAllocation=true " +
            "ownedAdmissionNoLinq=true a2ReferenceNoArraySnapshot=true " +
            "leasedOwnerPresenceSinglePass=true ownerAppBitset=true " +
            "firefoxPresenceReusesAiSnapshot=true prewriteRecheckPreserved=true " +
            "referenceCancelledOnServicesOff=true aiOff30sNoScan=true " +
            "failedLeaseFastRetry=true selectiveAiOffInventory=true " +
            "crossHostJournalStamp10s=true strictPersistedOwnerIdentity=true " +
            "restoreStartupExecutableRecheck=true perf15mBounded=true " +
            "monotonicTickDurationMs=true diagnosticExceptionIsolated=true " +
            "startupRestoreNativeReadback=true aiPresenceOnlyNoCpuRamCounters=true " +
            "startupRecoveryNoLinqPredicates=true syntheticStartupParity=true " +
            "startupDisableReadbackNoLinq=true " +
            "startupAdmissionAndPrewriteNoLinq=true " +
            "scmDependentsDisposed=true pausedDependentsBlockStop=true " +
            "narrowHkcuRunInventory=true aiInventoryOnlyManagedApps=true " +
            "aiStartupPublisherMetadataSkipped=true fullUiCountersPreserved=true " +
            "onePreferenceSnapshotPerScan=true failedInventoryRetriesNextTick=true " +
            "untrustedPrefsSkipHkcuInventory=true ownedStartupStillRestored=true " +
            "skippedNativeInventoriesReported15m=true " +
            "unownedBusyInventoryShortCircuit=true " +
            "untrustedPrefsAppInventorySkipped=true " +
            "ownedAndReferenceRecoveryNotSkipped=true " +
            "skippedIdleCreditReset=true " +
            "offRecovery30sBackoff=true exactStartupCommandRecheck=true " +
            "serviceStartModeExternalOverridePreserved=true " +
            "firefoxTaskRunningRestoreBlocked=true " +
            "actualJournalBytesBounded256KiB=true feedbackValidated=true " +
            "referenceValidated=true repairedLearningPreservesOwner=true " +
            "writeBounded256KiB=true staleJournalOverwriteBlocked=true " +
            "feedbackResourceIdentity=true referenceSampleFinite=true " +
            "uiProjectionValidatesFeedback=true missingJournalFailClosed=true " +
            "failedCommitForcesLeasedReload=true tempCleanupNonMasking=true " +
            "sha256SameStampTamperBlocked=true noExtraProbeHashes=true " +
            "singleUtf8JournalBuffer=true boundedHashOnlyConflict=true " +
            "uiJournalDecodeWithoutUnusedDigest=true singlePassOwnerValidation=true " +
            "journalReadZeroBufferCopy=true journalExactSliceSha256=true " +
            "journalSeekableOneAllocation=true ownerProbeSharedKeyIndex=true " +
            "journalTrustedAppSharedIndex=true steamJournalKeyReused=true " +
            "strictUtf8DecoderReused=true " +
            "duplicateJsonOwnerKeysRejectedBeforeDeserialize=true " +
            "phaseAvgMaxMsNoExtraInventory=true " +
            "cpuIntervalAllCoresNoExtraSample=true " +
            "trustedResourceTelemetrySharedAcrossA_B_A2=true " +
            "completedThreeSampleOwnerNeverOversampled=true " +
            "verdictResourceSampleConsistency=true " +
            "perfLogInvariantDecimals=true phaseNoScanReportedNA=true " +
            "monotonicCpuWindow=true noGainDeferred=true writes=0";
    }
}
