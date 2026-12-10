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
