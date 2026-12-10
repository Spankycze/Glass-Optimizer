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

    private async Task<(int, AiMaintenanceFeedbackVerdict)> EvaluateCandidateBAndVerdictAsync(AiSystemRuntimeItemState state, DateTime nowUtc, CancellationToken token, string phase, AiSystemRuntimeItemState sampled)
    {
        var (candidateHandled, candidateResult) = await EvaluateCandidateBPhaseAsync(state, nowUtc, token, phase, sampled);
        if (candidateHandled) return candidateResult;

        AiMaintenanceFeedbackVerdict verdict = AiMaintenanceFeedbackPolicy.EvaluateAba(
            sampled.BaselineLoadPercent ?? double.NaN,
            sampled.CandidateLoadPercent ?? double.NaN,
            sampled.VerificationSamples,
            sampled.VerificationLoadTotal,
            sampled.CandidateLoadMin,
            sampled.CandidateLoadMax,
            sampled.VerificationLoadMin,
            sampled.VerificationLoadMax);

        if (!verdict.Ready)
            return (2, default!);

        // A/B/A confidence is invalid when Windows or the user changed
        // the restored reference A outside AI. Preserve that external
        // choice; never automatically overwrite it with a new B.
        if (sampled.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            TaskRuntimeState liveReference =
                TaskSchedulerComService.GetRuntimeState(sampled.Id, token);
            if (!AiMaintenanceRevalidationPolicy.MatchesTrialPhase(
                    liveReference.Enabled, "ReferenceA"))
            {
                AbandonExternallyOverriddenTaskTrial(sampled,
                    "task disabled externally during reference A", "ReferenceA", false, nowUtc);
                _quietLoadSamples.Clear();
                return (2, default!);
            }
            if (verdict.Accepted)
            {
                string? blocked = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
                    liveReference, nowUtc);
                if (blocked == null &&
                    AiManagedTaskHoldPolicy.SavedScheduleIsDueSoon(
                        sampled.OriginalTaskNextRunUtc, nowUtc))
                    blocked = "saved pre-disable scheduled run is now due";
                if (blocked != null)
                {
                    await RestoreMaintenanceTrialAsync(sampled,
                        "final scheduler safety check: " + blocked, token).ConfigureAwait(false);
                    _quietLoadSamples.Clear();
                    return (2, default!);
                }
            }
        }
        return (0, verdict);
    }

    private async Task<int> ApplyPendingVerdictAsync(AiSystemRuntimeItemState state, DateTime nowUtc, CancellationToken token, AiSystemRuntimeItemState sampled, AiMaintenanceFeedbackVerdict verdict)
    {
        var (acceptedHandled, acceptedCode, ramEvidence) = await ApplyPendingVerdictChecksPhaseAsync(state, sampled, verdict, token);
        if (acceptedHandled) return acceptedCode;
        if (verdict.Accepted)
        {
            await ApplyPendingVerdictReapplyPhaseAsync(state, sampled, token, verdict, ramEvidence, nowUtc);
        }
        else
        {
            await RestoreMaintenanceTrialAsync(sampled, verdict.Reason, token,
                AiMaintenanceCandidatePolicy.IsMeasuredNoBenefit(verdict)).ConfigureAwait(false);
        }

        _quietLoadSamples.Clear();
        return 0;
    }
}

