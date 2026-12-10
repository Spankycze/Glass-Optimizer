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
    private async Task EvaluateTasksAsync(
        AiSystemRuntimeConfig config,
        bool quietEnough,
        bool fullDiscovery,
        AdaptivePowerRuntimeStatus? candidatePowerStatus,
        CancellationToken token)
    {
        DateTime nowUtc = DateTime.UtcNow;
        // Allocate the COM request list only after a qualifying task is
        // found. A fast foreground check with no AI owner needs zero COM.
        List<string>? candidates = null;
        bool fastRecoveryOnly = !quietEnough && !fullDiscovery;
        for (int i = 0; i < TaskAllowlist.Length; i++)
        {
            string path = TaskAllowlist[i];
            AiSystemRuntimeItemState state;
            if (fastRecoveryOnly)
            {
                // No recorded owner/observation/pending mutation: don't create
                // a dummy journal row or a freshly allocated task|path key.
                if (!_items.TryGetValue(TaskAllowlistKeys[i], out state))
                    continue;
            }
            else
                state = GetState("task", path);
            if (AiMaintenanceWriteAheadPolicy.IsUnownedPending(state))
            {
                _recoverInterruptedTrials = true;
                SetBlocked("task", path,
                    "pending journal without confirmed AI ownership; no Windows write");
                continue;
            }
            if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, nowUtc))
                continue;
            if (!state.Managed && state.Rollbacks >= 2)
                continue;
            if (!AiMaintenanceSchedulingPolicy.NeedsFastTaskRuntimeRead(
                    quietEnough, fullDiscovery, state))
            {
                var suspended =
                    AiMaintenanceSchedulingPolicy.SuspendUnownedTaskObservation(state);
                if (!ReferenceEquals(suspended, state))
                    _items[TaskAllowlistKeys[i]] = suspended;
                continue;
            }
            (candidates ??= new List<string>(
                fastRecoveryOnly ? 4 : TaskAllowlist.Length)).Add(path);
        }

        if (candidates is null)
            return;

        IReadOnlyDictionary<string, TaskRuntimeState> taskStates;
        var unreadableTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            taskStates = TaskSchedulerComService.GetRuntimeStates(candidates, token, unreadableTasks);
        }
        catch (Exception ex)
        {
            _lastError = "Task Scheduler batch snapshot: " + ex.GetBaseException().Message;
            LogService.Error("ai-system", "AI System Runtime task batch snapshot failed", ex);
            return;
        }

        // Fast foreground recovery must never build/rank the full 28-task
        // opportunity array merely to check one owned Task Scheduler row.
        // Full discovery and quiet-window A/B/A preserve measured ranking.
        int[]? taskOrder = null;
        string[]? installedTaskCandidates = null;
        if (!fastRecoveryOnly)
        {
            // Task Scheduler COM, not a hardcoded 2019/2020 task list,
            // decides what can be considered for a NEW experiment. The
            // original IDs stay available for owned/pending recovery.
            installedTaskCandidates = WindowsComponentCatalogPolicy.PresentInSnapshot(
                TaskAllowlist,
                new HashSet<string>(taskStates.Keys, StringComparer.OrdinalIgnoreCase));
            int taskStart = _taskCandidateCursor;
            _taskCandidateCursor = AiMaintenanceCandidatePolicy.NextCursor(
                taskStart, installedTaskCandidates.Length);
            taskOrder = AiMaintenanceOpportunityPolicy.OrderedIndices(
                "task", installedTaskCandidates, taskStart, _items, DateTime.UtcNow);
        }
        int candidateCount = fastRecoveryOnly ? candidates.Count : installedTaskCandidates!.Length;
        double? quietBaselineLoad = null;
        int quietBaselineCount = -1;
        for (int offset = 0; offset < candidateCount; offset++)
        {
            string path = fastRecoveryOnly
                ? candidates[offset] : installedTaskCandidates![taskOrder![offset]];
            token.ThrowIfCancellationRequested();
            if (!path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
            {
                SetBlocked("task", path, "není Windows systémový task");
                continue;
            }

            AiSystemRuntimeItemState state = GetState("task", path);
            if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, DateTime.UtcNow))
                continue;
            if (!state.Managed && state.Rollbacks >= 2)
            {
                SetBlocked("task", path, "AI learned protection • opakovaně obnoveno systémem");
                continue;
            }

            // Never label unqueried fast-scan candidates as not installed.
            // Only owned/pending entries were sent to Task Scheduler COM.
            if (!AiMaintenanceSchedulingPolicy.NeedsFastTaskRuntimeRead(
                    quietEnough, fullDiscovery, state))
                continue;
            if (!taskStates.TryGetValue(path, out TaskRuntimeState taskState))
            {
                // Absence from Task Scheduler and failure to read a task are
                // distinct outcomes; never claim absent on an access error.
                SetBlocked("task", path, unreadableTasks.Contains(path)
                    ? "task status unreadable" : "not installed");
                continue;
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
                continue;
            }

            // A previously disabled task running on demand is a genuine
            // demand signal even if COM still reports Enabled=false.
            if (AiManagedTaskDemandPolicy.RequiresImmediateRestore(state, taskState))
            {
                RestoreManagedTaskForSchedule(state,
                    "task executed while AI-disabled", DateTime.UtcNow, token,
                    externallyNeeded: true);
                continue;
            }

            if (state.Managed && state.Sleeping && !enabled &&
                AiManagedTaskHoldPolicy.ReleaseReason(state, DateTime.UtcNow) is string releaseReason)
            {
                RestoreManagedTaskForSchedule(state, releaseReason, DateTime.UtcNow, token);
                continue;
            }

            if (!quietEnough || !enabled)
            {
                ResetObservation("task", path);
                continue;
            }

            // Use the same policy at initial eligibility and final A/B/A
            // readback. A task that just became overdue, or has future
            // last-run metadata, must not be disabled on stale assumptions.
            string? unsafeTask = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
                taskState, nowUtc);
            if (unsafeTask != null)
            {
                SetBlocked("task", path, "task is active or scheduled: " + unsafeTask);
                continue;
            }

            DateTime observationNow = DateTime.UtcNow;
            DateTime observed = AiMaintenanceOpportunityPolicy.CandidateObservationStart(
                observationNow, _quietEpochStartUtc ?? observationNow,
                state.ObservationSinceUtc, config.ObservationSeconds, "task", state);
            state = state with { ObservationSinceUtc = observed, BlockedReason = string.Empty };
            _items[Key("task", path)] = state;
            if (observationNow - observed < TimeSpan.FromSeconds(AiMaintenanceOpportunityPolicy.CandidateObservationSeconds(
                    config.ObservationSeconds, "task", state, observationNow)))
                continue;
            if (_maintenanceMutationCommitted)
                continue;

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
                continue;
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
                continue;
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
                continue;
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
                continue;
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
            return;
        }

        await Task.CompletedTask;
    }


    // A fast foreground pass only needs current managed-service status and
    // the short-cadence Wi-Fi/print demand evidence. The periodic discovery
    // still uses GetServices for the complete SCM + per-user inventory.
    private static readonly string[] FastDemandServiceNames =
    {
        "WlanSvc", "Spooler", "PrintNotify",
        "PrintDeviceConfigurationService", "PrintScanBrokerService"
    };
}
