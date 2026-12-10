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

    private (bool Handled, string? Path, AiSystemRuntimeItemState? State, TaskRuntimeState? TaskState, bool Enabled) EvaluateTaskItemGate(
        CancellationToken token, bool quietEnough, bool fullDiscovery, bool fastRecoveryOnly,
        List<string>? candidates, int[]? taskOrder, string[]? installedTaskCandidates,
        IReadOnlyDictionary<string, TaskRuntimeState> taskStates, HashSet<string> unreadableTasks, int offset)
    {
        string path = fastRecoveryOnly
            ? candidates[offset] : installedTaskCandidates![taskOrder![offset]];
        token.ThrowIfCancellationRequested();
        if (!path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
        {
            SetBlocked("task", path, "není Windows systémový task");
            return (true, path, null, null, false);
        }

        AiSystemRuntimeItemState state = GetState("task", path);
        if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, DateTime.UtcNow))
            return (true, path, state, null, false);
        if (!state.Managed && state.Rollbacks >= 2)
        {
            SetBlocked("task", path, "AI learned protection • opakovaně obnoveno systémem");
            return (true, path, state, null, false);
        }

        // Never label unqueried fast-scan candidates as not installed.
        // Only owned/pending entries were sent to Task Scheduler COM.
        if (!AiMaintenanceSchedulingPolicy.NeedsFastTaskRuntimeRead(
                quietEnough, fullDiscovery, state))
            return (true, path, state, null, false);
        if (!taskStates.TryGetValue(path, out TaskRuntimeState taskState))
        {
            // Absence from Task Scheduler and failure to read a task are
            // distinct outcomes; never claim absent on an access error.
            SetBlocked("task", path, unreadableTasks.Contains(path)
                ? "task status unreadable" : "not installed");
            return (true, path, state, null, false);
        }
        bool enabled = taskState.Enabled;
        return (false, path, state, taskState, enabled);
    }

    private bool EvaluateTaskItemRestoreGuard(string path, AiSystemRuntimeItemState state, TaskRuntimeState taskState, bool enabled, bool quietEnough, CancellationToken token)
    {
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
            return true;
        }

        // A previously disabled task running on demand is a genuine
        // demand signal even if COM still reports Enabled=false.
        if (AiManagedTaskDemandPolicy.RequiresImmediateRestore(state, taskState))
        {
            RestoreManagedTaskForSchedule(state,
                "task executed while AI-disabled", DateTime.UtcNow, token,
                externallyNeeded: true);
            return true;
        }

        if (state.Managed && state.Sleeping && !enabled &&
            AiManagedTaskHoldPolicy.ReleaseReason(state, DateTime.UtcNow) is string releaseReason)
        {
            RestoreManagedTaskForSchedule(state, releaseReason, DateTime.UtcNow, token);
            return true;
        }

        if (!quietEnough || !enabled)
        {
            ResetObservation("task", path);
            return true;
        }
        return false;
    }

    private (int Flow, double? QuietBaselineLoad, int QuietBaselineCount) EvaluateTaskItemTrial(
        string path, AiSystemRuntimeItemState state, TaskRuntimeState taskState, AiSystemRuntimeConfig config,
        CancellationToken token, DateTime nowUtc, AdaptivePowerRuntimeStatus? candidatePowerStatus,
        double? quietBaselineLoad, int quietBaselineCount)
    {
        var eligibility = EvaluateTaskItemEligibilityPhase(path, state, taskState, config, nowUtc, quietBaselineLoad, quietBaselineCount);
        if (eligibility.Handled) return (eligibility.Flow, eligibility.QuietBaselineLoad, eligibility.QuietBaselineCount);
        return EvaluateTaskItemMutationPhase(path, eligibility.State, config, token, candidatePowerStatus, eligibility.QuietBaselineLoad, eligibility.QuietBaselineCount, eligibility.BaselineLoad);
    }
}

