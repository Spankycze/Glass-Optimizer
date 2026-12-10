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

    private static async Task RestoreAllCorePhaseAsync(AiSystemResourceManagerService service, CancellationToken token)
    {
                await service.RestoreAllAsync(token).ConfigureAwait(false);
                string? searchRestore = service._searchOptimization.Tick(enabled: false);
                if (!string.IsNullOrEmpty(service._searchOptimization.LastError))
                    throw new IOException("Windows Search restore: " +
                        service._searchOptimization.LastError);
                if (searchRestore != null)
                    AppendAction("service", "WSearch", "AI restore", searchRestore);
                string? pnpRestore = await service._unusedPnpDevices.TickAsync(
                    aiAllowed: false, bluetoothOwned: false, token).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(service._unusedPnpDevices.LastError))
                    throw new IOException("Device Manager restore: " +
                        service._unusedPnpDevices.LastError);
                if (pnpRestore != null)
                    AppendAction("device", "Intel USB Bluetooth", "AI restore", pnpRestore);
                string? locationRestore = service._locationOptimization.Tick(
                    serviceAutomationEnabled: false);
                if (!string.IsNullOrEmpty(service._locationOptimization.LastError))
                    throw new IOException("Geolocation restore: " +
                        service._locationOptimization.LastError);
                if (locationRestore != null)
                    AppendAction("service", "lfsvc", "AI restore", locationRestore);
                string? bluetoothRestore = service._bluetoothOptimization.Tick(enabled: false);
                if (!string.IsNullOrEmpty(service._bluetoothOptimization.LastError))
                    throw new IOException("Bluetooth restore: " +
                        service._bluetoothOptimization.LastError);
                if (bluetoothRestore != null)
                    AppendAction("service", "bthserv", "AI restore", bluetoothRestore);
                string? maintenanceRestore = service._searchMaintenanceTask.Tick(
                    enabled: false, token);
                if (!string.IsNullOrEmpty(service._searchMaintenanceTask.LastError))
                    throw new IOException("Windows Search task restore: " +
                        service._searchMaintenanceTask.LastError);
                if (maintenanceRestore != null)
                    AppendAction("task",
                        @"\Microsoft\Windows\Shell\IndexerAutomaticMaintenance",
                        "AI restore", maintenanceRestore);
                // Restore owned optional tasks alongside other AI resource
                // scopes; never leave user-disabled AI experiments behind.
                service._optionalTasks.Tick(enabled: false, TaskAllowlist, token);
                if (!string.IsNullOrEmpty(service._optionalTasks.LastError))
                    throw new IOException("Optional task restore: " +
                        service._optionalTasks.LastError);
    }

    private static async Task<Exception?> RestoreAllThirdPartyPhaseAsync(AiSystemResourceManagerService service, CancellationToken token)
    {
            try
            {
                await service._thirdPartyIdle.RestoreOwnedNowAsync(token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                LogService.Error("ai-system", "Third-party Restore all partly failed", ex);
                return ex;
            }
        return null;
    }
}

