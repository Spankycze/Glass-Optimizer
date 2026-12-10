using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerHostService
{

    private static async Task<object> ExecuteAsyncPhase(string action, string? arg, CancellationToken token)
    {
        return action.ToLowerInvariant() switch
        {
            // Read-only inventories are absent on purpose: a worker inherits this
            // process' token, so a child adds a launch and no privilege.
            "service-set" => await WorkerMutationService.SetServiceAsync(WorkerPayloads.Decode<ServiceChangeRequest>(arg), token),
            "service-set-batch" => await WorkerMutationService.SetServicesBatchAsync(WorkerPayloads.Decode<ServiceBatchRequest>(arg), token),
            "debloat-remove" => await WorkerMutationService.RemovePackageAsync(WorkerPayloads.Decode<DebloatPackageRequest>(arg), token),
            "debloat-restore" => await WorkerMutationService.RestorePackageAsync(WorkerPayloads.Decode<DebloatRestoreRequest>(arg), token),
            "repair-scan" => await SystemRepairDiagnosticsService.ScanLocalAsync(token),
            "repair-network" => await SystemRepairDiagnosticsService.FlushNetworkLocalAsync(token),
            "repair-bad-tweaks" => await SystemRepairDiagnosticsService.RepairBadTweaksLocalAsync(token),
            "default-guard-repair" => WindowsDefaultGuardService.RepairApprovedMachineOnce(
                WorkerPayloads.Decode<DefaultGuardMachineRepairRequest>(arg), token),
            "green-ethernet-disable" => NativeNicTuningService.DisableRealtekGreenEthernetNoRestart(token),
            "interface-mtu-set" => WorkerMutationService.SetInterfaceMtuAsync(
                WorkerPayloads.Decode<InterfaceMtuChangeRequest>(arg), token),
            "feature-set" => await WorkerMutationService.SetFeatureAsync(WorkerPayloads.Decode<FeatureRequest>(arg), token),
            "tweak-set" => await WorkerMutationService.SetTweakAsync(WorkerPayloads.Decode<TweakWorkerRequest>(arg), token),
            "tweak-restore" => await WorkerMutationService.RestoreTweakAsync(WorkerPayloads.Decode<TweakWorkerRequest>(arg), token),
            "process-run" => await WorkerMutationService.RunPrivilegedProcessAsync(WorkerPayloads.Decode<PrivilegedProcessRequest>(arg), token),
            "intel-bluetooth-device-state" => await WorkerMutationService.SetIntelBluetoothDeviceStateAsync(WorkerPayloads.Decode<IntelBluetoothDeviceStateRequest>(arg), token),
            "disconnected-usb-hid-remove" => WorkerMutationService.RemoveDisconnectedUsbHidDeviceAsync(
                WorkerPayloads.Decode<DisconnectedUsbHidRemoveRequest>(arg), token),
            "windows-update-pause" => await WorkerMutationService.SetWindowsUpdatePauseAsync(WorkerPayloads.Decode<BooleanMutationRequest>(arg), token),
            "task-set" => await WorkerMutationService.SetTaskAsync(WorkerPayloads.Decode<TaskStateChangeRequest>(arg), token),
            "task-set-batch" => await WorkerMutationService.SetTasksBatchAsync(WorkerPayloads.Decode<TaskStateBatchRequest>(arg), token),
            "usb-power-disable" => await UsbPowerMutationService.DisableDevicePowerSavingAsync(token),
            "startup-set" => await WorkerMutationService.SetStartupAsync(WorkerPayloads.Decode<StartupStateChangeRequest>(arg), token),
            "startup-delete" => await WorkerMutationService.DeleteStartupAsync(WorkerPayloads.Decode<StartupDeleteRequest>(arg), token),
            "modernizer-adaptive" => await WorkerMutationService.ApplyModernizerAdaptiveAsync(WorkerPayloads.Decode<ModernizerAdaptiveRequest>(arg), token),
            "modernizer-startup-apply" => await WorkerMutationService.ApplyModernizerStartupAsync(token),
            "modernizer-startup-restore" => await WorkerMutationService.RestoreModernizerStartupAsync(token),
            "modernizer-maintenance-apply" => await WorkerMutationService.ApplyModernizerMaintenanceAsync(token),
            "modernizer-maintenance-restore" => await WorkerMutationService.RestoreModernizerMaintenanceAsync(token),
            "modernizer-vendor-apply" => await WorkerMutationService.ApplyModernizerVendorAsync(token),
            "modernizer-vendor-restore" => await WorkerMutationService.RestoreModernizerVendorAsync(token),
            "modernizer-network-optimize" => await WorkerMutationService.OptimizeModernizerNetworkAsync(token),
            "modernizer-network-restore" => await WorkerMutationService.RestoreModernizerNetworkAsync(token),
            "modernizer-retrim" => await WorkerMutationService.RetrimModernizerAsync(token),
            "sfc" => await WorkerMutationService.RunSfcAsync(token),
            "dism-repair" => await WorkerMutationService.RunDismRepairAsync(token),
            "ai-option" => await WorkerMutationService.RunAiOptionAsync(WorkerPayloads.Decode<AiWorkerRequest>(arg), token),
            "stream-smoke" => await RunStreamSmokeAsync(token),
            "delay-smoke" => await RunDelaySmokeAsync(token),
            "selfdiag" => await SelfDiagnosticsService.RunLocalAsync(token),
            _ => throw new InvalidOperationException("Unknown worker action: " + action)
        };
    }
}

