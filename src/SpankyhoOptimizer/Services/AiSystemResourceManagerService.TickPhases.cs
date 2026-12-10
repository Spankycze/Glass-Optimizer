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

    private bool TickSearchOptimization(AiSystemRuntimeConfig config)
    {
        // A real, user-authorized service opt-out is independent of A/B/A idle
        // experiments: indexing otherwise keeps running while the PC is used.
        // Consent is in admin-owned AI config or user-scoped HKCU; no UI added.
        // FanAgent's existing elevated task owns the mutation and read-back.
        bool searchAutomationEnabled = config.Enabled && config.ServicesEnabled &&
            (config.DisableWindowsSearchIndexing ||
             _searchOptimization.UserRequestsDisable());
        string? searchAction = _searchOptimization.Tick(searchAutomationEnabled);
        if (searchAction != null)
        {
            _lastAction = searchAction;
            string searchKind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopeSearch, searchAction, out string nativeKind)
                ? nativeKind
                : searchAction.Contains("restored", StringComparison.OrdinalIgnoreCase)
                    ? "AI restore" : "automatic opt-out";
            AppendAction("service", "WSearch", searchKind, searchAction);
        }
        if (!string.IsNullOrEmpty(_searchOptimization.LastError))
            _lastError = "Windows Search: " + _searchOptimization.LastError;
        else if (_lastError.StartsWith("Windows Search: ", StringComparison.Ordinal))
            _lastError = string.Empty;
        return searchAutomationEnabled;
    }

    private void TickLocationOptimization(AiSystemRuntimeConfig config)
    {
        // Geolocation is a USER-disabled Windows feature only when both
        // machine and current-user privacy stores positively say Deny.
        // Existing elevated FanAgent owns only lfsvc, with original
        // Manual/Running state journaled and restored on consent change.
        string? locationAction = _locationOptimization.Tick(
            config.Enabled && config.ServicesEnabled);
        if (locationAction != null)
        {
            _lastAction = locationAction;
            string kind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopeServiceOptOut, locationAction, out string nativeKind)
                ? nativeKind
                : locationAction.Contains("restored",
                    StringComparison.OrdinalIgnoreCase) ? "AI restore" :
                    locationAction.Contains("external",
                        StringComparison.OrdinalIgnoreCase) ? "external override" :
                    "automatic opt-out";
            AppendAction("service", "lfsvc", kind, locationAction);
        }
        if (!string.IsNullOrEmpty(_locationOptimization.LastError))
            _lastError = "Geolocation: " + _locationOptimization.LastError;
        else if (_lastError.StartsWith("Geolocation: ", StringComparison.Ordinal))
            _lastError = string.Empty;
    }

    private void TickBluetoothOptimization(AiSystemRuntimeConfig config)
    {
        // A user explicitly opted out of Bluetooth on this PC. Only the
        // native Support Service is eligible, with original SCM mode saved,
        // an active Bluetooth peripheral guard and live stopped/disabled
        // read-back. No PnP radio/driver or unrelated service is changed.
        string? bluetoothAction = _bluetoothOptimization.Tick(
            config.Enabled && config.ServicesEnabled &&
            _bluetoothOptimization.UserRequestsDisable());
        if (bluetoothAction != null)
        {
            _lastAction = bluetoothAction;
            string kind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopeServiceOptOut, bluetoothAction, out string nativeKind)
                ? nativeKind
                : bluetoothAction.Contains("restored",
                    StringComparison.OrdinalIgnoreCase) ? "AI restore" :
                    bluetoothAction.Contains("external",
                        StringComparison.OrdinalIgnoreCase) ? "external override" :
                    "automatic opt-out";
            AppendAction("service", "bthserv", kind, bluetoothAction);
        }
        if (!string.IsNullOrEmpty(_bluetoothOptimization.LastError))
            _lastError = "Bluetooth: " + _bluetoothOptimization.LastError;
        else if (_lastError.StartsWith("Bluetooth: ", StringComparison.Ordinal))
            _lastError = string.Empty;
    }

    private async Task TickUnusedPnpDevicesAsync(AiSystemRuntimeConfig config, CancellationToken token)
    {
        // User opted in to Device Manager optimization as well as Bluetooth.
        // Only the positively identified unused Intel BT USB radio is
        // actionable; no network, HID, display, disk or kernel driver changes.
        string? pnpAction = await _unusedPnpDevices.TickAsync(
            config.Enabled && config.OptionalDevicesEnabled && config.ServicesEnabled &&
            _bluetoothOptimization.UserRequestsDisable(),
            _bluetoothOptimization.IsManaged, token).ConfigureAwait(false);
        if (pnpAction != null)
        {
            _lastAction = pnpAction;
            string kind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopePnpDevice, pnpAction, out string nativeKind)
                ? nativeKind
                : pnpAction.Contains("enabled", StringComparison.OrdinalIgnoreCase)
                    ? "AI restore" :
                    pnpAction.Contains("manually", StringComparison.OrdinalIgnoreCase)
                        ? "external override" :
                    pnpAction.Contains("recovered", StringComparison.OrdinalIgnoreCase)
                        ? "ownership recovered" : "automatic opt-out";
            AppendAction("device", "Intel USB Bluetooth", kind, pnpAction);
        }
        if (!string.IsNullOrEmpty(_unusedPnpDevices.LastError))
            _lastError = "Optional PnP: " + _unusedPnpDevices.LastError;
        else if (_lastError.StartsWith("Optional PnP: ", StringComparison.Ordinal))
            _lastError = string.Empty;
    }

    private void TickSearchMaintenanceTask(AiSystemRuntimeConfig config, CancellationToken token, bool searchAutomationEnabled)
    {
        // When AI owns the stopped Windows Search service, also disable
        // its still-enabled native maintenance schedule. A separate durable
        // journal restores the exact task when the search opt-out ends.
        string? maintenanceTaskAction = _searchMaintenanceTask.Tick(
            searchAutomationEnabled && config.ScheduledTasksEnabled &&
            _searchOptimization.IsManaged, token);
        if (maintenanceTaskAction != null)
        {
            _lastAction = maintenanceTaskAction;
            string kind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopeMaintenanceTask, maintenanceTaskAction, out string nativeKind)
                ? nativeKind
                : maintenanceTaskAction.Contains("restored",
                    StringComparison.OrdinalIgnoreCase) ? "AI restore" :
                    maintenanceTaskAction.Contains("recovered",
                        StringComparison.OrdinalIgnoreCase) ? "ownership recovered" :
                    maintenanceTaskAction.Contains("manually",
                        StringComparison.OrdinalIgnoreCase) ? "external override" :
                    "automatic opt-out";
            AppendAction("task", @"\Microsoft\Windows\Shell\IndexerAutomaticMaintenance",
                kind, maintenanceTaskAction);
        }
        if (!string.IsNullOrEmpty(_searchMaintenanceTask.LastError))
            _lastError = "Windows Search task: " + _searchMaintenanceTask.LastError;
        else if (_lastError.StartsWith("Windows Search task: ", StringComparison.Ordinal))
            _lastError = string.Empty;
    }

    private async Task<(AiSystemSmoothnessHealth? smoothnessSnapshot, bool inventoryPressure)> TickInventoryAsync(AiSystemRuntimeConfig config, CancellationToken token, DateTime now, bool gameActive)
    {
        // One immutable agent telemetry epoch is shared by the
        // service/task/driver quiet-window gates, including recovery and RAM
        // readback.
        AiSystemSmoothnessHealth? smoothnessSnapshot =
            AiSystemSmoothnessGuardService.ReadAgentSnapshot(now);
        // Expensive Task Scheduler COM and full Windows inventory work stays
        // behind the pressure gate; the last completed inventory remains
        // valid for display.
        bool preInventoryExperimentActive = AiPerformanceExperimentCoordinator.IsActive;
        bool inventoryPressure = RustNativeCore.TryAiResourceEvaluateTickGates(
            new RustNativeCore.AiResourceTickGateNativeInput
            {
                GameActive = (byte)(gameActive ? 1 : 0),
                ExperimentActive = (byte)(preInventoryExperimentActive ? 1 : 0),
                HasSmoothness = (byte)(smoothnessSnapshot != null ? 1 : 0),
                SmoothnessIsNormal = (byte)(smoothnessSnapshot?.State == "Normal" ? 1 : 0),
            },
            out int preInventoryGateMask)
            ? (preInventoryGateMask & RustNativeCore.AiTickGateInventoryPressure) != 0
            : gameActive ||
              smoothnessSnapshot is { State: not "Normal" } ||
              preInventoryExperimentActive;
        await _fullInventory.TickAsync(config.Enabled, inventoryPressure, token)
            .ConfigureAwait(false);
        return (smoothnessSnapshot, inventoryPressure);
    }

    private void TickOptionalTasks(AiSystemRuntimeConfig config, CancellationToken token, bool inventoryPressure)
    {
        // Optional tasks retain their independent consent, WAL and native
        // read-back, but cannot block this tick's foreground scheduling.
        var taskPreference = _optionalTasks.ReadUserPreference();
        bool taskAutomationEnabled = config.Enabled && config.ScheduledTasksEnabled;
        string? taskAction = _optionalTasks.Tick(
            taskAutomationEnabled && taskPreference.KeepOwned,
            taskAutomationEnabled && taskPreference.AllowNewWrites && !inventoryPressure
                ? TaskAllowlist : Array.Empty<string>(), token);
        if (taskAction != null)
        {
            _lastAction = taskAction;
            string taskActionKind = RustNativeCore.TryAiResourceClassifyActionKind(
                RustNativeCore.AiActionScopeOptionalTask, taskAction, out string nativeKind)
                ? nativeKind
                : taskAction.StartsWith("Scheduled tasks restored:",
                    StringComparison.Ordinal) ? "AI restore" :
                    taskAction.StartsWith("Scheduled task state recovered:",
                        StringComparison.Ordinal) ? "ownership recovered" : "automatic opt-out";
            AppendAction("task", "optional Windows task", taskActionKind, taskAction);
        }
        if (!string.IsNullOrEmpty(_optionalTasks.LastError))
            _lastError = "Optional task: " + _optionalTasks.LastError;
        else if (_lastError.StartsWith("Optional task: ", StringComparison.Ordinal))
            _lastError = string.Empty;
    }
}

