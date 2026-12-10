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
        await ApplyMaintenanceCandidateStateAsyncPhase(state, token, kindCode);
    }


}