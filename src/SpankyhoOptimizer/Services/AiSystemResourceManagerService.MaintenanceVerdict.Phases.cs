using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private async Task<(bool Handled, (int Flow, AiMaintenanceFeedbackVerdict Verdict) Result)> EvaluateCandidateBPhaseAsync(AiSystemRuntimeItemState state, DateTime nowUtc, CancellationToken token, string phase, AiSystemRuntimeItemState sampled)
    {
        if (phase.Equals("CandidateB", StringComparison.OrdinalIgnoreCase))
        {
            AiMaintenanceFeedbackVerdict candidateVerdict = AiMaintenanceFeedbackPolicy.Evaluate(
                sampled.BaselineLoadPercent ?? double.NaN,
                sampled.VerificationSamples,
                sampled.VerificationLoadTotal,
                sampled.VerificationLoadMin,
                sampled.VerificationLoadMax);

            if (!candidateVerdict.Ready)
                return (true, (2, default!));

            // Candidate B is only meaningful if the task is STILL disabled.
            // A user or Windows re-enable invalidates the measurement;
            // do not claim AI benefit or fight the external decision.
            if (sampled.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
            {
                TaskRuntimeState liveCandidate =
                    TaskSchedulerComService.GetRuntimeState(sampled.Id, token);
                if (!AiMaintenanceRevalidationPolicy.MatchesTrialPhase(
                        liveCandidate.Enabled, "CandidateB"))
                {
                    AbandonExternallyOverriddenTaskTrial(sampled,
                        "external task re-enable during Candidate B", "CandidateB", true, nowUtc);
                    _quietLoadSamples.Clear();
                return (true, (2, default!));
                }
            }

            if (!candidateVerdict.Accepted)
            {
                await RestoreMaintenanceTrialAsync(sampled, candidateVerdict.Reason, token,
                    AiMaintenanceCandidatePolicy.IsMeasuredNoBenefit(candidateVerdict)).ConfigureAwait(false);
                _quietLoadSamples.Clear();
                return (true, (2, default!));
            }

            double candidateLoad = sampled.VerificationLoadTotal / sampled.VerificationSamples;
            await RestoreMaintenanceReferenceStateAsync(sampled, token).ConfigureAwait(false);
            _items[Key(state.Kind, state.Id)] = sampled with
            {
                Sleeping = false,
                VerificationPhase = "ReferenceA",
                CandidateLoadPercent = candidateLoad,
                VerificationStartedUtc = nowUtc,
                VerificationLastSampleUtc = null,
                VerificationSamples = 0,
                VerificationLoadTotal = 0,
                CandidateLoadMin = sampled.VerificationLoadMin,
                CandidateLoadMax = sampled.VerificationLoadMax,
                CandidateMemorySamples = sampled.VerificationMemorySamples,
                CandidateAvailableRamMiB = sampled.VerificationMemorySamples ==
                    AiPassiveMemoryTrialPolicy.RequiredPhaseSamples
                    ? sampled.VerificationMemoryTotalMiB / sampled.VerificationMemorySamples
                    : null,
                CandidateMemoryMinMiB = sampled.VerificationMemoryMinMiB,
                CandidateMemoryMaxMiB = sampled.VerificationMemoryMaxMiB,
                VerificationMemorySamples = 0,
                VerificationMemoryTotalMiB = 0,
                VerificationMemoryMinMiB = null,
                VerificationMemoryMaxMiB = null,
                VerificationLastMemorySnapshotUtc = null,
                VerificationLoadMin = null,
                VerificationLoadMax = null,
                LastAction = "candidate promising; original restored for reference A",
                LastChangedUtc = nowUtc
            };
            _lastAction = $"{state.Kind} {state.Id}: measuring restored reference A";
            AppendAction(state.Kind, state.Id, "reference A",
                $"candidate={candidateLoad:0.00}% baseline={sampled.BaselineLoadPercent:0.00}%");
            LogService.Info("ai-system",
                $"AI_SYSTEM_ABA_REFERENCE kind={state.Kind} id={state.Id} candidate={candidateLoad:0.00}");
            _quietLoadSamples.Clear();
                return (true, (2, default!));
        }
        return (false, default);
    }

    private async Task<(bool Handled, int Code, AiPassiveMemoryTrialPolicy.Evidence RamEvidence)> ApplyPendingVerdictChecksPhaseAsync(AiSystemRuntimeItemState state, AiSystemRuntimeItemState sampled, AiMaintenanceFeedbackVerdict verdict, CancellationToken token)
    {
        AiPassiveMemoryTrialPolicy.Evidence ramEvidence =
            AiPassiveMemoryTrialPolicy.Evaluate(
                sampled.BaselineAvailableRamMiB,
                sampled.CandidateMemorySamples,
                sampled.CandidateAvailableRamMiB is double candidateRam
                    ? candidateRam * sampled.CandidateMemorySamples : double.NaN,
                sampled.CandidateMemoryMinMiB, sampled.CandidateMemoryMaxMiB,
                sampled.VerificationMemorySamples, sampled.VerificationMemoryTotalMiB,
                sampled.VerificationMemoryMinMiB, sampled.VerificationMemoryMaxMiB);

        if (verdict.Accepted)
        {
            // CPU improvement alone must not keep a Windows resource
            // disabled when stable, fresh 3+3 RAM A/B/A observations
            // prove an offsetting material memory regression. Missing
            // or noisy RAM data remain inconclusive, never fabricated.
            AiPassiveMemoryTrialPolicy.Regression memoryRegression =
                AiPassiveMemoryTrialPolicy.EvaluateRegression(
                    sampled.BaselineAvailableRamMiB,
                    sampled.CandidateMemorySamples,
                    sampled.CandidateAvailableRamMiB is double candidateRamForRisk
                        ? candidateRamForRisk * sampled.CandidateMemorySamples
                        : double.NaN,
                    sampled.CandidateMemoryMinMiB, sampled.CandidateMemoryMaxMiB,
                    sampled.VerificationMemorySamples, sampled.VerificationMemoryTotalMiB,
                    sampled.VerificationMemoryMinMiB, sampled.VerificationMemoryMaxMiB);
            if (AiPassiveMemoryTrialPolicy.OutweighsVerifiedCpuGain(
                    verdict, memoryRegression))
            {
                await RestoreMaintenanceTrialAsync(sampled,
                    $"CPU benefit outweighed by confirmed available RAM loss {memoryRegression.LostMiB:0.#} MiB",
                    token, measuredNoBenefit: true).ConfigureAwait(false);
                _quietLoadSamples.Clear();
            return (true, 2, ramEvidence);
            }

            // A/B/A proof describes earlier quiet CPU samples, not
            // a current grant to stop Windows resources. Re-read both
            // power/workload and same-agent smoothness immediately
            // before the SECOND mutation as well as the first.
            DateTime reapplyNow = DateTime.UtcNow;
            AdaptivePowerRuntimeStatus? reapplyPower =
                AdaptivePowerRuntimeService.ReadStatus();
            AiSystemSmoothnessHealth? reapplyHealth =
                AiSystemSmoothnessGuardService.ReadAgentSnapshot(reapplyNow);
            if (!AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(
                    reapplyPower, reapplyNow,
                    AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(
                        reapplyHealth, reapplyNow), _recoverInterruptedTrials))
            {
                await RestoreMaintenanceTrialAsync(sampled,
                    "A/B/A verified but foreground/game or safety evidence changed before reapply",
                    token).ConfigureAwait(false);
                _quietLoadSamples.Clear();
            return (true, 2, ramEvidence);
            }

            // Re-check service ownership, its live running state and
            // *current* dependent services before a second Stop.
            // These conditions can change during A/B/A collection.
            if (sampled.Kind.Equals("service", StringComparison.OrdinalIgnoreCase) &&
                TryGetServiceReapplyBlockReason(sampled.Id, sampled.OriginalServiceStart)
                    is string serviceBlock)
            {
                await RestoreMaintenanceTrialAsync(sampled,
                    "final service safety check: " + serviceBlock, token).ConfigureAwait(false);
                _quietLoadSamples.Clear();
            return (true, 2, ramEvidence);
            }
        }
        return (false, 0, ramEvidence);
    }

    private async Task ApplyPendingVerdictReapplyPhaseAsync(AiSystemRuntimeItemState state, AiSystemRuntimeItemState sampled, CancellationToken token, AiMaintenanceFeedbackVerdict verdict, AiPassiveMemoryTrialPolicy.Evidence ramEvidence, DateTime nowUtc)
    {
        // Journal the SECOND Candidate-B write just like the first:
        // a process crash after Stop/Disable must retain enough
        // durable ownership data to restore Windows on restart.
        AiSystemRuntimeItemState reapplyIntent =
            AiMaintenanceWriteAheadPolicy.CreateReapplyIntent(sampled);
        BeginWriteAheadMutation(sampled, reapplyIntent);
        await ApplyMaintenanceCandidateStateAsync(sampled, token).ConfigureAwait(false);
        AiSystemRuntimeItemState completedReapply = sampled with
        {
            Sleeping = true,
            BaselineLoadPercent = null,
            VerificationStartedUtc = null,
            VerificationLastSampleUtc = null,
            VerificationSamples = 0,
            VerificationLoadTotal = 0,
            PerformanceVerified = true,
            FailedBenefitTrials = 0,
            LastVerifiedBenefitAbsolute = verdict.ImprovementAbsolute,
            LastVerifiedBenefitPercent = verdict.ImprovementPercent,
            LastVerifiedAvailableRamBenefitMiB = ramEvidence.Confirmed
                ? ramEvidence.BenefitMiB : null,
            LastBenefitVerifiedUtc = nowUtc,
            BaselineAvailableRamMiB = null,
            VerificationMemorySamples = 0,
            VerificationMemoryTotalMiB = 0,
            VerificationMemoryMinMiB = null,
            VerificationMemoryMaxMiB = null,
            VerificationLastMemorySnapshotUtc = null,
            CandidateMemorySamples = 0,
            CandidateAvailableRamMiB = null,
            CandidateMemoryMinMiB = null,
            CandidateMemoryMaxMiB = null,
            VerificationPhase = string.Empty,
            CandidateLoadPercent = null,
            VerificationLoadMin = null,
            VerificationLoadMax = null,
            CandidateLoadMin = null,
            CandidateLoadMax = null,
            LastAction = "A/B/A verified: " + verdict.Reason,
            LastChangedUtc = nowUtc
        };
        CommitWriteAheadMutation(reapplyIntent, completedReapply);
        _lastAction = $"{state.Kind} {state.Id}: A/B/A benefit confirmed";
        AppendAction(state.Kind, state.Id, "verified A/B/A",
            verdict.Reason + (ramEvidence.Confirmed
                ? $"; passive available RAM +{ramEvidence.BenefitMiB:0.#} MiB vs restored reference"
                : "; RAM evidence inconclusive: " + ramEvidence.Reason));
        LogService.Info("ai-system",
            $"AI_SYSTEM_FEEDBACK_ACCEPT_ABA kind={state.Kind} id={state.Id} improvement={verdict.ImprovementPercent:0.0}% " +
            $"ramObservationMiB={(ramEvidence.Confirmed ? ramEvidence.BenefitMiB.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "inconclusive")}");
    }
}

