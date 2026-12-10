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
    private static int ClassifyItemKind(string? kind)
    {
        if (RustNativeCore.TryClassifyAiOpsItemKind(kind, out int nativeKind))
            return nativeKind;
        if (string.Equals(kind, "service", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.AiOpsItemKindService;
        if (string.Equals(kind, "task", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.AiOpsItemKindTask;
        if (string.Equals(kind, "driver", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.AiOpsItemKindDriver;
        return RustNativeCore.AiOpsItemKindUnknown;
    }

    private async Task RestoreMaintenanceReferenceStateAsync(
        AiSystemRuntimeItemState state,
        CancellationToken token)
    {
        int kindCode = ClassifyItemKind(state.Kind);
        if (kindCode == RustNativeCore.AiOpsItemKindService)
        {
            RequireFreshServiceIdentityForRestore(state);
            using var controller = new ServiceController(state.Id);
            controller.Refresh();
            int liveStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceReferenceTransitionPolicy.ServiceBlockReason(
                    state.OriginalServiceStart, liveStart, controller.Status)
                is string referenceBlock)
                throw new InvalidOperationException(
                    "reference A safety: " + referenceBlock);
            bool writeStart;
            if (RustNativeCore.TryPlanServiceRestoreWrites(
                    state.OriginalServiceStart, liveStart, state.WasRunningBefore,
                    controller.Status == ServiceControllerStatus.Stopped, out int writeMask))
            {
                writeStart = (writeMask & RustNativeCore.SvcRestoreFlagWriteStart) != 0;
            }
            else
            {
                writeStart = state.OriginalServiceStart is int orig && liveStart != orig;
            }
            if (writeStart && state.OriginalServiceStart is int originalStart)
                WriteServiceStartType(state.Id, originalStart);

            controller.Refresh();
            bool shouldStart = RustNativeCore.TryPlanServiceRestoreWrites(
                    state.OriginalServiceStart, liveStart, state.WasRunningBefore,
                    controller.Status == ServiceControllerStatus.Stopped, out int startMask)
                ? (startMask & RustNativeCore.SvcRestoreFlagStartService) != 0
                : state.WasRunningBefore && controller.Status == ServiceControllerStatus.Stopped;
            if (shouldStart)
            {
                controller.Start();
                controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
            }
            controller.Refresh();
            int restoredStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceReferenceTransitionPolicy.ServiceRestoreReadbackReason(
                    state.OriginalServiceStart, restoredStart,
                    state.WasRunningBefore, controller.Status)
                is string referenceRestoreFailure)
                throw new InvalidOperationException(
                    "Reference A service readback: " + referenceRestoreFailure);
        }
        else if (kindCode == RustNativeCore.AiOpsItemKindTask &&
                 state.OriginalTaskEnabled == true)
        {
            TaskRuntimeState before = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            if (AiMaintenanceReferenceTransitionPolicy.TaskBlockReason(before)
                is string referenceBlock)
                throw new InvalidOperationException(
                    "reference A safety: " + referenceBlock);
            TaskSchedulerComService.SetEnabled(state.Id, true, token);
            TaskRuntimeState after = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            if (!after.Enabled)
                throw new InvalidOperationException(
                    "Reference A task did not confirm Enabled=true.");
        }

        await Task.CompletedTask;
    }

    private async Task ApplyMaintenanceCandidateStateAsync(
        AiSystemRuntimeItemState state,
        CancellationToken token)
    {
        int kindCode = ClassifyItemKind(state.Kind);
        if (kindCode == RustNativeCore.AiOpsItemKindService)
        {
            // Reference A may finish while new service dependents start.
            // An earlier eligibility pass is not authority for this Stop.
            if (TryGetServiceReapplyBlockReason(
                    state.Id, state.OriginalServiceStart) is string liveBlock)
                throw new InvalidOperationException(
                    "service reference changed before Candidate B: " + liveBlock);
            using var controller = new ServiceController(state.Id);
            controller.Refresh();
            bool isStopped = controller.Status == ServiceControllerStatus.Stopped;
            bool stopService;
            bool demoteToDemand;
            if (RustNativeCore.TryPlanServiceCandidateApply(
                    isStopped, isStopped || controller.CanStop, state.OriginalServiceStart, out int applyPlan))
            {
                if (applyPlan == RustNativeCore.SvcApplyRejectCannotStop)
                    throw new InvalidOperationException("Service can no longer be stopped safely.");
                stopService = (applyPlan & RustNativeCore.SvcApplyFlagStopService) != 0;
                demoteToDemand = (applyPlan & RustNativeCore.SvcApplyFlagDemoteAutoToDemand) != 0;
            }
            else
            {
                if (!isStopped && !controller.CanStop)
                    throw new InvalidOperationException("Service can no longer be stopped safely.");
                stopService = !isStopped;
                demoteToDemand = state.OriginalServiceStart == 2;
            }
            if (stopService)
            {
                controller.Stop();
                controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
            }
            controller.Refresh();
            if (controller.Status != ServiceControllerStatus.Stopped)
                throw new InvalidOperationException("Candidate B service state did not apply.");

            if (demoteToDemand)
                WriteServiceStartType(state.Id, 3);

            controller.Refresh();
            int reapplyStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceRevalidationPolicy.ServiceCandidateReadbackReason(
                    state.OriginalServiceStart, reapplyStart, controller.Status)
                is string reapplyFailure)
                throw new InvalidOperationException(
                    "final Candidate B service readback: " + reapplyFailure);
        }
        else if (kindCode == RustNativeCore.AiOpsItemKindTask)
        {
            TaskRuntimeState fresh = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            string? schedulerBlock = AiMaintenanceRevalidationPolicy.TaskReapplyBlockReason(
                fresh, DateTime.UtcNow);
            if (schedulerBlock == null)
                schedulerBlock = AiTaskTriggerSafetyPolicy.BlockReason(
                    TaskSchedulerComService.TryGetTaskXml(state.Id),
                    fresh.NextRunUtc, DateTime.UtcNow);
            if (schedulerBlock == null &&
                AiManagedTaskHoldPolicy.SavedScheduleIsDueSoon(
                    state.OriginalTaskNextRunUtc, DateTime.UtcNow))
                schedulerBlock = "original scheduled deadline is due again";
            if (schedulerBlock != null)
                throw new InvalidOperationException(
                    "task scheduler changed before Candidate B: " + schedulerBlock);
            TaskSchedulerComService.SetEnabled(state.Id, false, token);
            TaskRuntimeState after = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            if (AiMaintenanceRevalidationPolicy.TaskDisableReadbackReason(
                    fresh, after) is string readbackFailure)
                throw new InvalidOperationException(
                    "final Candidate B task readback: " + readbackFailure);
        }

        await Task.CompletedTask;
    }

    private void RestoreManagedTaskForSchedule(
        AiSystemRuntimeItemState state, string reason, DateTime nowUtc,
        CancellationToken token, bool externallyNeeded = false)
    {
        // A successful background optimization is not permission to suppress
        // scheduled Windows maintenance forever. Only re-enable a task that
        // AI itself originally disabled. Never count release as OS rejection.
        if (state.OriginalTaskEnabled != true)
            throw new InvalidOperationException(
                "Cannot release AI task without proof it was initially enabled.");

        TaskRuntimeState current = TaskSchedulerComService.GetRuntimeState(state.Id, token);
        bool reference = string.Equals(state.VerificationPhase, "ReferenceA",
            StringComparison.OrdinalIgnoreCase);
        if (RustNativeCore.TryPlanTaskScheduleRestore(
                state.OriginalTaskEnabled == true, current.Enabled, reference, out int taskPlan))
        {
            if (taskPlan == RustNativeCore.TaskRestoreRejectMissingOriginal)
                throw new InvalidOperationException(
                    "Cannot release AI task without proof it was initially enabled.");
            if (taskPlan == RustNativeCore.TaskRestoreAbandonExternalReenable)
            {
                AbandonExternallyOverriddenTaskTrial(state,
                    "external task re-enable detected during scheduled release",
                    "CandidateB", true, nowUtc);
                return;
            }
            if (taskPlan == RustNativeCore.TaskRestoreAbandonExternalDisableRefA)
            {
                AbandonExternallyOverriddenTaskTrial(state,
                    "task disabled externally during reference A release",
                    "ReferenceA", false, nowUtc);
                return;
            }
            if (taskPlan == RustNativeCore.TaskRestoreEnableAndVerify)
            {
                TaskSchedulerComService.SetEnabled(state.Id, true, token);
                TaskRuntimeState readback = TaskSchedulerComService.GetRuntimeState(state.Id, token);
                if (!readback.Enabled)
                    throw new InvalidOperationException(
                        "Scheduled AI task restore did not confirm Enabled=true.");
            }
        }
        else
        {
            if (current.Enabled && !reference)
            {
                AbandonExternallyOverriddenTaskTrial(state,
                    "external task re-enable detected during scheduled release",
                    "CandidateB", true, nowUtc);
                return;
            }
            if (reference && !current.Enabled)
            {
                AbandonExternallyOverriddenTaskTrial(state,
                    "task disabled externally during reference A release",
                    "ReferenceA", false, nowUtc);
                return;
            }
            if (!current.Enabled)
            {
                TaskSchedulerComService.SetEnabled(state.Id, true, token);
                TaskRuntimeState readback = TaskSchedulerComService.GetRuntimeState(state.Id, token);
                if (!readback.Enabled)
                    throw new InvalidOperationException(
                        "Scheduled AI task restore did not confirm Enabled=true.");
            }
        }

        int nextRollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
            state.Rollbacks, externallyNeeded);
        TimeSpan cooldown = externallyNeeded
            ? AiMaintenanceCandidatePolicy.RestoreCooldown(nextRollbacks, true)
            : AiManagedTaskHoldPolicy.RecoveryCooldown;
        AiSystemRuntimeItemState released =
            AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                AiMaintenanceOwnershipPolicy.Relinquish(
                    state, nowUtc, "task scheduling restored", cooldown),
                externallyNeeded);
        _items[Key(state.Kind, state.Id)] = released with
        {
            Managed = false,
            Sleeping = false,
            Rollbacks = nextRollbacks,
            PerformanceVerified = false,
            ObservationSinceUtc = null,
            CooldownUntilUtc = nowUtc.Add(cooldown),
            OriginalTaskNextRunUtc = null,
            BaselineLoadPercent = null,
            VerificationStartedUtc = null,
            VerificationLastSampleUtc = null,
            VerificationSamples = 0,
            VerificationLoadTotal = 0,
            VerificationPhase = string.Empty,
            CandidateLoadPercent = null,
            VerificationLoadMin = null,
            VerificationLoadMax = null,
            CandidateLoadMin = null,
            CandidateLoadMax = null,
            BlockedReason = externallyNeeded
                ? "Windows executed disabled task; future scheduling restored"
                : "AI released scheduled task for normal Windows maintenance",
            LastAction = "AI schedule-aware restore: " + reason,
            LastChangedUtc = nowUtc
        };
        _restoredCount++;
        _lastAction = externallyNeeded
            ? $"Task {ShortTask(state.Id)}: live execution restored future scheduling"
            : $"Task {ShortTask(state.Id)}: scheduled maintenance preserved";
        AppendAction("task", state.Id,
            externallyNeeded ? "live-demand restored" : "schedule-aware restored",
            reason);
        LogService.Info("ai-system",
            $"AI_SYSTEM_TASK_SCHEDULE_RESTORE id={state.Id} reason={reason} " +
            $"externallyNeeded={externallyNeeded} learnedRollbacks={nextRollbacks} verificationPreserved=false");
    }


}
