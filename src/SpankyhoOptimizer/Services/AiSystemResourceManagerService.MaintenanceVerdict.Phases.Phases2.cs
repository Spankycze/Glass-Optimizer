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

    private async Task<(bool Handled, int Code)> ApplyPendingVerdictAcceptedPhaseAsync(AiSystemRuntimeItemState sampled, AiMaintenanceFeedbackVerdict verdict, CancellationToken token)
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
            return (true, 2);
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
            return (true, 2);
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
            return (true, 2);
            }
        return (false, 0);
    }
}

