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

    private (bool Handled, int Flow, double? QuietBaselineLoad, int QuietBaselineCount, AiSystemRuntimeItemState State, double BaselineLoad) EvaluateTaskItemEligibilityPhase(
        string path, AiSystemRuntimeItemState state, TaskRuntimeState taskState, AiSystemRuntimeConfig config, DateTime nowUtc, double? quietBaselineLoad, int quietBaselineCount)
    {
        // Use the same policy at initial eligibility and final A/B/A
        // readback. A task that just became overdue, or has future
        // last-run metadata, must not be disabled on stale assumptions.
        string? unsafeTask = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
            taskState, nowUtc);
        if (unsafeTask != null)
        {
            SetBlocked("task", path, "task is active or scheduled: " + unsafeTask);
            return (true, 2, quietBaselineLoad, quietBaselineCount, state, 0);
        }

        DateTime observationNow = DateTime.UtcNow;
        DateTime observed = AiMaintenanceOpportunityPolicy.CandidateObservationStart(
            observationNow, _quietEpochStartUtc ?? observationNow,
            state.ObservationSinceUtc, config.ObservationSeconds, "task", state);
        state = state with { ObservationSinceUtc = observed, BlockedReason = string.Empty };
        _items[Key("task", path)] = state;
        if (observationNow - observed < TimeSpan.FromSeconds(AiMaintenanceOpportunityPolicy.CandidateObservationSeconds(
                config.ObservationSeconds, "task", state, observationNow)))
            return (true, 2, quietBaselineLoad, quietBaselineCount, state, 0);
        if (_maintenanceMutationCommitted)
            return (true, 2, quietBaselineLoad, quietBaselineCount, state, 0);

        // Restore paths can clear the queue between candidates.
        int quietSampleCount = _quietLoadSamples.Count;
        if (quietBaselineLoad is null || quietBaselineCount != quietSampleCount)
        {
            quietBaselineLoad = AiBackgroundPerformancePolicy.MedianLoad(_quietLoadSamples);
            quietBaselineCount = quietSampleCount;
        }
        double baselineLoad = quietBaselineLoad.Value;
        if (!double.IsFinite(baselineLoad) || baselineLoad < 0.75)
        {
            SetBlocked("task", path, "baseline výkonu není dostatečně stabilní");
            return (true, 2, quietBaselineLoad, quietBaselineCount, state, 0);
        }
        return (false, 0, quietBaselineLoad, quietBaselineCount, state, baselineLoad);
    }

    private (int Flow, double? QuietBaselineLoad, int QuietBaselineCount) EvaluateTaskItemMutationPhase(
        string path, AiSystemRuntimeItemState state, AiSystemRuntimeConfig config, CancellationToken token, AdaptivePowerRuntimeStatus? candidatePowerStatus, double? quietBaselineLoad, int quietBaselineCount, double baselineLoad)
    {
        // Scheduled task state can change between batch COM snapshot and
        // the observation deadline. Probe live state at the mutation
        // boundary; never disable a task that started or is now due.
        TaskRuntimeState freshTask = TaskSchedulerComService.GetRuntimeState(path, token);
        string? finalTaskBlock = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
            freshTask, DateTime.UtcNow);
        if (finalTaskBlock != null)
        {
            SetBlocked("task", path, "revalidated before AI trial: " + finalTaskBlock);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        // Batch COM + per-task readback may be slow. Do not use old
        // file telemetry to allow a new task mutation.
        DateTime trialNow = DateTime.UtcNow;
        AiSystemSmoothnessHealth? trialSnapshot =
            AiSystemSmoothnessGuardService.ReadAgentSnapshot(trialNow);
        if (!AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(
                candidatePowerStatus, trialNow,
                AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(
                    trialSnapshot, trialNow), _recoverInterruptedTrials))
        {
            SetBlocked("task", path,
                "fresh AI CPU/RAM/disk quiet evidence lost before task mutation");
            return (2, quietBaselineLoad, quietBaselineCount);
        }
        double? baselineAvailableRam = AiPassiveMemoryTrialPolicy.FreshAvailableMiB(
            trialSnapshot, trialNow, null, null);
        // An event/logon/idle-triggered task may have no meaningful
        // NextRunTime. Never disable it based on a quiet clock gap.
        if (AiTaskTriggerSafetyPolicy.BlockReason(
                TaskSchedulerComService.TryGetTaskXml(path),
                freshTask.NextRunUtc, DateTime.UtcNow) is string triggerBlock)
        {
            SetBlocked("task", path, "task trigger safety: " + triggerBlock);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        AiSystemRuntimeItemState intent = state with
        {
            Managed = true,
            Sleeping = true,
            OriginalTaskEnabled = true,
            OriginalTaskNextRunUtc = freshTask.NextRunUtc,
            VerificationStartedUtc = DateTime.UtcNow,
            VerificationPhase = "CandidateB",
            PerformanceVerified = false,
            PendingMutation = AiMaintenanceWriteAheadPolicy.TaskDisable
        };
        BeginWriteAheadMutation(state, intent);

        TaskSchedulerComService.SetEnabled(path, false, token);
        TaskRuntimeState afterDisable =
            TaskSchedulerComService.GetRuntimeState(path, token);
        if (AiMaintenanceRevalidationPolicy.TaskDisableReadbackReason(
                freshTask, afterDisable) is string readbackFailure)
            throw new InvalidOperationException(
                "initial Candidate B task readback: " + readbackFailure);

        AiSystemRuntimeItemState completed = MarkTrialStarted(
            intent with
            {
                Managed = true,
                Sleeping = true,
                OriginalTaskEnabled = true,
                OriginalTaskNextRunUtc = freshTask.NextRunUtc
            },
            config.ActionCooldownSeconds, baselineLoad, baselineAvailableRam);
        CommitWriteAheadMutation(intent, completed);
        _quietLoadSamples.Clear();
        _maintenanceMutationCommitted = true;
        _lastAction = $"Task {ShortTask(path)}: measured background-pressure trial";
        AppendAction("task", path, "disabled", "stable measured background pressure");
        LogService.Info("ai-system", $"AI_SYSTEM_TASK_SLEEP path={path} measuredPressure=true");
        return (3, quietBaselineLoad, quietBaselineCount);
    }
}

