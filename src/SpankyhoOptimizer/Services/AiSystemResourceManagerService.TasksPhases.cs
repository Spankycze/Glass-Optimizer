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

    private List<string>? CollectFastRecoveryTaskCandidates(bool quietEnough, bool fullDiscovery, DateTime nowUtc, bool fastRecoveryOnly)
    {
        // Allocate the COM request list only after a qualifying task is
        // found. A fast foreground check with no AI owner needs zero COM.
        List<string>? candidates = null;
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
        return candidates;
    }

    private IReadOnlyDictionary<string, TaskRuntimeState>? ReadTaskRuntimeStates(CancellationToken token, List<string>? candidates, HashSet<string> unreadableTasks)
    {
        IReadOnlyDictionary<string, TaskRuntimeState> taskStates;
        try
        {
            taskStates = TaskSchedulerComService.GetRuntimeStates(candidates, token, unreadableTasks);
        }
        catch (Exception ex)
        {
            _lastError = "Task Scheduler batch snapshot: " + ex.GetBaseException().Message;
            LogService.Error("ai-system", "AI System Runtime task batch snapshot failed", ex);
            return null;
        }
        return taskStates;
    }

    private (int[]? TaskOrder, string[]? InstalledTaskCandidates) ComputeTaskOrder(bool fastRecoveryOnly, IReadOnlyDictionary<string, TaskRuntimeState> taskStates)
    {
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
        return (taskOrder, installedTaskCandidates);
    }
}

