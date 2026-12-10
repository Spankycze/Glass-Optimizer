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

    private async Task<(bool Handled, (int Flow, AiMaintenanceFeedbackVerdict Verdict) Result)> EvaluateCandidateBInnerPhaseAsync(AiSystemRuntimeItemState state, DateTime nowUtc, CancellationToken token, AiSystemRuntimeItemState sampled)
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
}

