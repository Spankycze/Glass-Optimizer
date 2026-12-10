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
            return await EvaluateCandidateBInnerPhaseAsync(state, nowUtc, token, sampled);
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
            var (handled, code) = await ApplyPendingVerdictAcceptedPhaseAsync(sampled, verdict, token);
            if (handled) return (true, code, ramEvidence);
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

