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
        bool fastRecoveryOnly = !quietEnough && !fullDiscovery;
        List<string>? candidates = CollectFastRecoveryTaskCandidates(quietEnough, fullDiscovery, nowUtc, fastRecoveryOnly);
        if (candidates is null)
            return;

        var unreadableTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var taskStates = ReadTaskRuntimeStates(token, candidates, unreadableTasks);
        if (taskStates is null) return;

        (var taskOrder, var installedTaskCandidates) = ComputeTaskOrder(fastRecoveryOnly, taskStates);
        int candidateCount = fastRecoveryOnly ? candidates.Count : installedTaskCandidates!.Length;
        double? quietBaselineLoad = null;
        int quietBaselineCount = -1;
        for (int offset = 0; offset < candidateCount; offset++)
        {
            (var itemFlow, quietBaselineLoad, quietBaselineCount) = EvaluateTaskItem(token, config, quietEnough, fullDiscovery, candidatePowerStatus, fastRecoveryOnly, candidates, taskOrder, installedTaskCandidates, taskStates, unreadableTasks, quietBaselineLoad, quietBaselineCount, offset, nowUtc);
            if (itemFlow == 1) break;
            if (itemFlow == 2) continue;
            if (itemFlow == 3) return;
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
