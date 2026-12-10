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

    private bool RestoreServiceBranchPhase(AiSystemRuntimeItemState state)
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
                return true;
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
        return false;
    }

    private bool RestoreTaskBranchPhase(AiSystemRuntimeItemState state, CancellationToken token)
    {
        if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase))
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
                return true;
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
        return false;
    }
}

