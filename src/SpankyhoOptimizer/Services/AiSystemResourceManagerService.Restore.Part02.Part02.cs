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
    private async Task RecoverWriteAheadIntentAsync(
        AiSystemRuntimeItemState state, DateTime now, CancellationToken token)
    {
        string kind = state.Kind;
        string key = Key(kind, state.Id);
        if (!AiMaintenanceWriteAheadPolicy.IsExpected(kind, state.PendingMutation))
        {
            _items[key] = AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                "unrecognized durable AI intent; Windows left unchanged", TimeSpan.FromHours(12));
            return;
        }

        if (kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            TaskRuntimeState current = TaskSchedulerComService.GetRuntimeState(state.Id, token);
            string decision = AiMaintenanceWriteAheadPolicy.TaskRecoveryState(
                state.OriginalTaskEnabled, current.Enabled);
            if (decision == "restore")
            {
                RestoreManagedTaskForSchedule(state,
                    "recovered durable task-disable intent after agent restart", now, token);
            }
            else
                _items[key] = AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                    "task write-ahead intent was not applied or externally overridden",
                    TimeSpan.FromHours(12));
            return;
        }

        int actualStart = ReadServiceStartType(state.Id);
        if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(actualStart))
            throw new InvalidOperationException(
                "write-ahead recovery Start unreadable; retain original durable owner for retry");
        if (kind.Equals("driver", StringComparison.OrdinalIgnoreCase))
        {
            string decision = AiMaintenanceWriteAheadPolicy.DriverRecoveryState(
                state.OriginalServiceStart, actualStart);
            if (decision == "restore")
            {
                WriteServiceStartType(state.Id, state.OriginalServiceStart!.Value);
                int restoredStart = ReadServiceStartType(state.Id);
                if (AiMaintenanceWriteAheadPolicy.DriverRestoreReadbackReason(
                        state.OriginalServiceStart, restoredStart) is string failure)
                    throw new InvalidOperationException(
                        "AI driver crash recovery readback: " + failure);
            }
            _items[key] = AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                "driver write-ahead intent recovered: " + decision,
                TimeSpan.FromHours(12));
            return;
        }

        using var controller = new ServiceController(state.Id);
        controller.Refresh();
        if (controller.Status is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped))
            throw new InvalidOperationException("Service is transitioning; retry ownership recovery.");

        string serviceDecision = AiMaintenanceWriteAheadPolicy.ServiceRecoveryState(
            state.OriginalServiceStart, actualStart,
            controller.Status == ServiceControllerStatus.Running);
        if (serviceDecision == "restore")
        {
            // Only the recorded AI-owned stop/mode can be reverted. Never
            // overwrite a start mode that differs from both old and AI mode.
            await RestoreServiceAsync(state, controller,
                "recovered durable service-stop intent", token,
                externallyNeeded: false).ConfigureAwait(false);
        }
        else
            _items[key] = AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                "service write-ahead intent recovered: " + serviceDecision,
                TimeSpan.FromHours(12));
    }

    private async Task RestoreMaintenanceTrialAsync(
        AiSystemRuntimeItemState state,
        string reason,
        CancellationToken token,
        bool measuredNoBenefit = false)
    {
        if (state.Kind.Equals("service", StringComparison.OrdinalIgnoreCase))
        {
            // Restoration does not grant ownership over an external/manual
            // Start-mode change that occurred during the A/B/A experiment.
            int actualStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(actualStart))
                throw new InvalidOperationException(
                    "A/B/A rollback service Start unreadable; do not discard original ownership");
            if (!AiMaintenanceOwnershipPolicy.ServiceStartStillOwned(
                    state.OriginalServiceStart, actualStart, state.VerificationPhase))
            {
                _items[Key(state.Kind, state.Id)] =
                    AiMaintenanceOwnershipPolicy.Relinquish(state, DateTime.UtcNow,
                        "external service start-mode override; AI yielded",
                        TimeSpan.FromHours(12));
                _lastAction = $"Service {state.Id}: external start mode preserved";
                AppendAction("service", state.Id, "external override",
                    "trial restore skipped after external start-mode change");
                return;
            }
            // A changed ServiceDll or ImagePath must not be launched by
            // an A/B/A rollback merely because the Start value is still ours.
            RequireFreshServiceIdentityForRestore(state);
            using var controller = new ServiceController(state.Id);
            if (state.OriginalServiceStart is int originalStart)
                WriteServiceStartType(state.Id, originalStart);

            controller.Refresh();
            if (state.WasRunningBefore && controller.Status == ServiceControllerStatus.Stopped)
            {
                controller.Start();
                controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
            }
            controller.Refresh();
            int restoredStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceReferenceTransitionPolicy.ServiceRestoreReadbackReason(
                    state.OriginalServiceStart, restoredStart,
                    state.WasRunningBefore, controller.Status) is string restoreFailure)
                throw new InvalidOperationException(
                    "AI service rollback readback: " + restoreFailure);
        }
        else if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            // An asynchronous rollback must not re-enable a task that was
            // manually disabled during Reference A, or claim ownership over
            // a task Windows already re-enabled during Candidate B.
            TaskRuntimeState liveTask = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            if (!AiMaintenanceOwnershipPolicy.TaskEnableStillOwned(
                    state.OriginalTaskEnabled, liveTask.Enabled,
                    state.VerificationPhase))
            {
                _items[Key(state.Kind, state.Id)] =
                    AiMaintenanceOwnershipPolicy.Relinquish(state, DateTime.UtcNow,
                        "task enabled state changed or original state unknown; external choice preserved",
                        TimeSpan.FromHours(12));
                _lastAction = $"Task {ShortTask(state.Id)}: external scheduler choice preserved";
                AppendAction("task", state.Id, "external override",
                    "trial rollback skipped; task enable ownership lost");
                return;
            }
            if (!liveTask.Enabled)
                TaskSchedulerComService.SetEnabled(state.Id, true, token);
            TaskRuntimeState confirmed = TaskSchedulerComService.GetRuntimeState(
                state.Id, token);
            if (AiMaintenanceReferenceTransitionPolicy.TaskRestoreReadbackReason(
                    state.OriginalTaskEnabled, confirmed) is string restoreFailure)
                throw new InvalidOperationException(
                    "AI task rollback readback: " + restoreFailure);
        }

        int failedBenefitTrials = measuredNoBenefit
            ? AiMaintenanceCandidatePolicy.NextFailureCount(state.FailedBenefitTrials)
            : state.FailedBenefitTrials;
        TimeSpan recoveryCooldown = measuredNoBenefit
            ? AiMaintenanceCandidatePolicy.RetryCooldown(failedBenefitTrials)
            : TimeSpan.FromHours(12);
        // The OS state is restored: terminally release the mutation owner
        // and all candidate/reference CPU+RAM samples. Preserve only durable
        // outcome learning; a measured failure invalidates old CPU/RAM wins.
        DateTime completedAt = DateTime.UtcNow;
        AiSystemRuntimeItemState released =
            AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                AiMaintenanceOwnershipPolicy.Relinquish(
                    state, completedAt, "trial rolled back: " + reason,
                    recoveryCooldown),
                measuredNoBenefit);
        _items[Key(state.Kind, state.Id)] = ClearVerifiedTrial(released with
        {
            Managed = false,
            Sleeping = false,
            FailedBenefitTrials = failedBenefitTrials,
            LastVerifiedBenefitAbsolute = measuredNoBenefit
                ? 0 : state.LastVerifiedBenefitAbsolute,
            LastBenefitVerifiedUtc = measuredNoBenefit
                ? null : state.LastBenefitVerifiedUtc,
            LastVerifiedBenefitPercent = measuredNoBenefit
                ? 0 : state.LastVerifiedBenefitPercent,
            BlockedReason = measuredNoBenefit
                ? $"no measured benefit after {failedBenefitTrials} trials; next retry in {recoveryCooldown.TotalHours:0} h"
                : "trial rolled back: " + reason,
            CooldownUntilUtc = DateTime.UtcNow.Add(recoveryCooldown),
            LastAction = "trial rolled back: " + reason,
            LastChangedUtc = DateTime.UtcNow
        });
        _restoredCount++;
        _lastAction = $"{state.Kind} {state.Id}: no measured benefit -> restored";
        AppendAction(state.Kind, state.Id, "trial rollback", reason);
        LogService.Info("ai-system",
            $"AI_SYSTEM_FEEDBACK_REJECT kind={state.Kind} id={state.Id} " +
            $"reason={reason} learnedFailures={failedBenefitTrials} retryHours={recoveryCooldown.TotalHours:0}");
        await Task.CompletedTask;
    }
}
