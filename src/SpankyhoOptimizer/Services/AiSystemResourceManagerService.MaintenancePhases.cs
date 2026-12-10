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

    private async Task<int> EvaluatePendingItemAsync(
        AiSystemRuntimeItemState state,
        bool comparableQuietSample,
        bool stopUnsafeTrials,
        double loadPercent,
        DateTime nowUtc,
        AiSystemSmoothnessHealth? agentSmoothness,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            int flow = await InspectLivePhaseAsync(state, stopUnsafeTrials, nowUtc, token).ConfigureAwait(false);
            if (flow != 0) return flow;
            (flow, var phase, var sampled) = SamplePendingItem(state, comparableQuietSample, loadPercent, nowUtc, agentSmoothness);
            if (flow != 0) return flow;
            (flow, var verdict) = await EvaluateCandidateBAndVerdictAsync(state, nowUtc, token, phase, sampled).ConfigureAwait(false);
            if (flow != 0) return flow;
            return await ApplyPendingVerdictAsync(state, nowUtc, token, sampled, verdict).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _lastError = $"Feedback {state.Kind}/{state.Id}: {ex.GetBaseException().Message}";
            LogService.Error("ai-system", "AI maintenance feedback failed", ex);
        }
        return 0;
    }

    private async Task<int> InspectLivePhaseAsync(AiSystemRuntimeItemState state, bool stopUnsafeTrials, DateTime nowUtc, CancellationToken token)
    {
        // Always inspect the actual phase BEFORE timeout, workload
        // rollback or adding samples. External changes outrank our
        // cached ownership journal; never overwrite user/OS choices
        // or treat the experiment as causal performance evidence.
        string livePhase = string.IsNullOrWhiteSpace(state.VerificationPhase)
            ? "CandidateB" : state.VerificationPhase;
        if (state.Kind.Equals("service", StringComparison.OrdinalIgnoreCase))
        {
            using var service = new ServiceController(state.Id);
            service.Refresh();
            int liveStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(liveStart))
                throw new InvalidOperationException(
                    "A/B/A service Start unreadable; retain ownership until live SCM evidence returns");
            string? external = AiMaintenanceTrialConsistencyPolicy.ServiceMismatch(
                service.Status, liveStart, state.OriginalServiceStart, livePhase);
            if (external != null)
            {
                AbandonExternallyOverriddenServiceTrial(
                    state, livePhase, service.Status, liveStart, external, nowUtc);
                _quietLoadSamples.Clear();
                return 2;
            }
        }
        else if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            TaskRuntimeState liveTask = TaskSchedulerComService.GetRuntimeState(state.Id, token);
            // Disabled tasks can still be launched on demand by
            // Windows. Live execution is proof the task is needed;
            // restore our disabled scheduling before yielding.
            if (AiManagedTaskDemandPolicy.RequiresImmediateRestore(state, liveTask))
            {
                RestoreManagedTaskForSchedule(state,
                    "task executed despite AI disable", nowUtc, token,
                    externallyNeeded: true);
                _quietLoadSamples.Clear();
                return 2;
            }
            string? external = AiMaintenanceTrialConsistencyPolicy.TaskMismatch(
                liveTask, livePhase);
            if (external != null)
            {
                AbandonExternallyOverriddenTaskTrial(state, external, livePhase,
                    liveTask.Enabled || liveTask.Running, nowUtc);
                _quietLoadSamples.Clear();
                return 2;
            }
        }

        if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase) &&
            AiManagedTaskHoldPolicy.ReleaseReason(state, nowUtc) is string dueReason)
        {
            // Even when the task has no new COM NextRunTime while
            // disabled, its saved pre-disable deadline is authoritative.
            // This is an AI-owned planned release, not a failed trial.
            RestoreManagedTaskForSchedule(state, dueReason, nowUtc, token);
            _quietLoadSamples.Clear();
            return 2;
        }

        if (AiMaintenanceTrialTimePolicy.InvalidPhaseReason(
                state.VerificationStartedUtc, state.VerificationLastSampleUtc,
                nowUtc, state.VerificationSamples) is string phaseTimeReason)
        {
            await RestoreMaintenanceTrialAsync(
                state, "A/B/A time evidence invalid: " + phaseTimeReason,
                token).ConfigureAwait(false);
            _quietLoadSamples.Clear();
            return 2;
        }

        // An active game or genuine CPU/RAM pressure must not leave a
        // service/task candidate in its experimental state for 30 minutes.
        if (stopUnsafeTrials)
        {
            await RestoreMaintenanceTrialAsync(state,
                "A/B/A stopped: unsafe or missing CPU/RAM evidence", token).ConfigureAwait(false);
            _quietLoadSamples.Clear();
            return 2;
        }
        return 0;
    }

    private (int, string, AiSystemRuntimeItemState) SamplePendingItem(AiSystemRuntimeItemState state, bool comparableQuietSample, double loadPercent, DateTime nowUtc, AiSystemSmoothnessHealth? agentSmoothness)
    {
        if (!comparableQuietSample)
            return (2, string.Empty, state);

        if (state.VerificationLastSampleUtc is DateTime lastSample &&
            nowUtc - lastSample < AiBackgroundPerformancePolicy.MinimumSampleGap)
            return (2, string.Empty, state);

        string phase = string.IsNullOrWhiteSpace(state.VerificationPhase)
            ? "CandidateB"
            : state.VerificationPhase;

        // Reuse FanAgent's 30-second physical-memory snapshot.
        // Never count a repeated, stale or pre-phase reading as a
        // second RAM observation. CPU A/B/A remains independent.
        // The same FanAgent's immutable 30s physical-memory sample
        // was captured at tick entry. A disk fallback may belong to
        // an earlier process and is not valid A/B/A attribution.
        AiSystemSmoothnessHealth? memoryHealth = agentSmoothness;
        double? availableRamMiB = AiPassiveMemoryTrialPolicy.FreshAvailableMiB(
            memoryHealth, nowUtc, state.VerificationLastMemorySnapshotUtc,
            state.VerificationStartedUtc);
        AiSystemRuntimeItemState sampled = state with
        {
            VerificationMemorySamples = state.VerificationMemorySamples +
                (availableRamMiB.HasValue ? 1 : 0),
            VerificationMemoryTotalMiB = state.VerificationMemoryTotalMiB +
                availableRamMiB.GetValueOrDefault(),
            VerificationMemoryMinMiB = availableRamMiB is double ramMin
                ? Math.Min(state.VerificationMemoryMinMiB ?? ramMin, ramMin)
                : state.VerificationMemoryMinMiB,
            VerificationMemoryMaxMiB = availableRamMiB is double ramMax
                ? Math.Max(state.VerificationMemoryMaxMiB ?? ramMax, ramMax)
                : state.VerificationMemoryMaxMiB,
            VerificationLastMemorySnapshotUtc = availableRamMiB.HasValue
                ? memoryHealth!.UpdatedUtc : state.VerificationLastMemorySnapshotUtc,
            VerificationLastSampleUtc = nowUtc,
            VerificationSamples = state.VerificationSamples + 1,
            VerificationLoadTotal = state.VerificationLoadTotal + loadPercent,
            VerificationLoadMin = state.VerificationLoadMin is double previousMin
                ? Math.Min(previousMin, loadPercent)
                : loadPercent,
            VerificationLoadMax = state.VerificationLoadMax is double previousMax
                ? Math.Max(previousMax, loadPercent)
                : loadPercent,
            LastAction = $"{phase} feedback {state.VerificationSamples + 1}/{AiMaintenanceFeedbackPolicy.RequiredCandidateSamples}"
        };
        _items[Key(state.Kind, state.Id)] = sampled;
        return (0, phase, sampled);
    }
}

