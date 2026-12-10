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

    private async Task<int> InspectLivePhaseAsyncPhase2(AiSystemRuntimeItemState state, bool stopUnsafeTrials, DateTime nowUtc, CancellationToken token, string livePhase)
    {
        if (state.Kind.Equals("service", StringComparison.OrdinalIgnoreCase))
        {
            using var service = new ServiceController(state.Id);
            service.Refresh();
            int liveStart = ReadServiceStartType(state.Id);
            if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(liveStart))
                throw new InvalidOperationException(
                    "A/B/A service Start unreadable; retain ownership until live SCM evidence returns");
            string? external = AiMaintenanceTrialConsistencyPolicy.ServiceMismatch(
                service.Status, liveStart, state.OriginalServiceStart, livePhase);
            if (external != null)
            {
                AbandonExternallyOverriddenServiceTrial(
                    state, livePhase, service.Status, liveStart, external, nowUtc);
                _quietLoadSamples.Clear();
                return 2;
            }
        }
        else if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            TaskRuntimeState liveTask = TaskSchedulerComService.GetRuntimeState(state.Id, token);
            // Disabled tasks can still be launched on demand by
            // Windows. Live execution is proof the task is needed;
            // restore our disabled scheduling before yielding.
            if (AiManagedTaskDemandPolicy.RequiresImmediateRestore(state, liveTask))
            {
                RestoreManagedTaskForSchedule(state,
                    "task executed despite AI disable", nowUtc, token,
                    externallyNeeded: true);
                _quietLoadSamples.Clear();
                return 2;
            }
            string? external = AiMaintenanceTrialConsistencyPolicy.TaskMismatch(
                liveTask, livePhase);
            if (external != null)
            {
                AbandonExternallyOverriddenTaskTrial(state, external, livePhase,
                    liveTask.Enabled || liveTask.Running, nowUtc);
                _quietLoadSamples.Clear();
                return 2;
            }
        }

        return await InspectLivePhaseAsyncPhase(state, stopUnsafeTrials, nowUtc, token);
    }
}
