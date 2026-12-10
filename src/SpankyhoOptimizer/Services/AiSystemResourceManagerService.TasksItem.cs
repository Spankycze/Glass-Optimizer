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
        var gate = EvaluateTaskItemGate(token, quietEnough, fullDiscovery, fastRecoveryOnly, candidates, taskOrder, installedTaskCandidates, taskStates, unreadableTasks, offset);
        if (gate.Handled) return (2, quietBaselineLoad, quietBaselineCount);
        if (EvaluateTaskItemRestoreGuard(gate.Path!, gate.State!, gate.TaskState!.Value, gate.Enabled, quietEnough, token))
            return (2, quietBaselineLoad, quietBaselineCount);
        return EvaluateTaskItemTrial(gate.Path!, gate.State!, gate.TaskState!.Value, config, token, nowUtc, candidatePowerStatus, quietBaselineLoad, quietBaselineCount);
    }
}

