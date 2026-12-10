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

    private (int Flow, double? QuietBaselineLoad, int QuietBaselineCount) EvaluateTaskItem(CancellationToken token, AiSystemRuntimeConfig config, bool quietEnough, bool fullDiscovery, AdaptivePowerRuntimeStatus? candidatePowerStatus, bool fastRecoveryOnly, List<string>? candidates, int[]? taskOrder, string[]? installedTaskCandidates, IReadOnlyDictionary<string, TaskRuntimeState> taskStates, HashSet<string> unreadableTasks, double? quietBaselineLoad, int quietBaselineCount, int offset, DateTime nowUtc)
    {
        string path = fastRecoveryOnly
            ? candidates[offset] : installedTaskCandidates![taskOrder![offset]];
        token.ThrowIfCancellationRequested();
        if (!path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
        {
            SetBlocked("task", path, "není Windows systémový task");
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        AiSystemRuntimeItemState state = GetState("task", path);
        if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, DateTime.UtcNow))
            return (2, quietBaselineLoad, quietBaselineCount);
        if (!state.Managed && state.Rollbacks >= 2)
        {
            SetBlocked("task", path, "AI learned protection • opakovaně obnoveno systémem");
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        // Never label unqueried fast-scan candidates as not installed.
        // Only owned/pending entries were sent to Task Scheduler COM.
        if (!AiMaintenanceSchedulingPolicy.NeedsFastTaskRuntimeRead(
                quietEnough, fullDiscovery, state))
            return (2, quietBaselineLoad, quietBaselineCount);
        if (!taskStates.TryGetValue(path, out TaskRuntimeState taskState))
        {
            // Absence from Task Scheduler and failure to read a task are
            // distinct outcomes; never claim absent on an access error.
            SetBlocked("task", path, unreadableTasks.Contains(path)
                ? "task status unreadable" : "not installed");
            return (2, quietBaselineLoad, quietBaselineCount);
        }
        bool enabled = taskState.Enabled;

        if (state.Managed && state.Sleeping && enabled)
        {
            int rollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                state.Rollbacks, externallyNeeded: true);
            // An external task re-enable disproves a presently safe
            // disabled hold; old measured savings must not boost its
            // ranking when cooldown expires.
            _items[Key("task", path)] =
                AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                    AiMaintenanceOwnershipPolicy.Relinquish(
                        state, DateTime.UtcNow,
                        "external task enable; AI yielded",
                        rollbacks >= 2 ? TimeSpan.FromHours(6)
                            : TimeSpan.FromMinutes(30)),
                    externallyNeeded: true) with
            {
                Managed = false,
                Sleeping = false,
                Rollbacks = rollbacks,
                BlockedReason = rollbacks >= 2 ? "opakovaně obnoveno systémem / pravděpodobně potřebné" : string.Empty,
                CooldownUntilUtc = DateTime.UtcNow.Add(rollbacks >= 2 ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(30)),
                LastAction = "externally restored / assumed needed",
                LastChangedUtc = DateTime.UtcNow
            };
            _restoredCount++;
            _lastAction = $"Task {ShortTask(path)}: needed again";
            AppendAction("task", path, "restored externally", rollbacks >= 2
                ? "opakovaně obnoveno systémem"
                : "systém task znovu povolil");
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        // A previously disabled task running on demand is a genuine
        // demand signal even if COM still reports Enabled=false.
        if (AiManagedTaskDemandPolicy.RequiresImmediateRestore(state, taskState))
        {
            RestoreManagedTaskForSchedule(state,
                "task executed while AI-disabled", DateTime.UtcNow, token,
                externallyNeeded: true);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        if (state.Managed && state.Sleeping && !enabled &&
            AiManagedTaskHoldPolicy.ReleaseReason(state, DateTime.UtcNow) is string releaseReason)
        {
            RestoreManagedTaskForSchedule(state, releaseReason, DateTime.UtcNow, token);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        if (!quietEnough || !enabled)
        {
            ResetObservation("task", path);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        // Use the same policy at initial eligibility and final A/B/A
        // readback. A task that just became overdue, or has future
        // last-run metadata, must not be disabled on stale assumptions.
        string? unsafeTask = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
            taskState, nowUtc);
        if (unsafeTask != null)
        {
            SetBlocked("task", path, "task is active or scheduled: " + unsafeTask);
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        DateTime observationNow = DateTime.UtcNow;
        DateTime observed = AiMaintenanceOpportunityPolicy.CandidateObservationStart(
            observationNow, _quietEpochStartUtc ?? observationNow,
            state.ObservationSinceUtc, config.ObservationSeconds, "task", state);
        state = state with { ObservationSinceUtc = observed, BlockedReason = string.Empty };
        _items[Key("task", path)] = state;
        if (observationNow - observed < TimeSpan.FromSeconds(AiMaintenanceOpportunityPolicy.CandidateObservationSeconds(
                config.ObservationSeconds, "task", state, observationNow)))
            return (2, quietBaselineLoad, quietBaselineCount);
        if (_maintenanceMutationCommitted)
            return (2, quietBaselineLoad, quietBaselineCount);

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
            return (2, quietBaselineLoad, quietBaselineCount);
        }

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

