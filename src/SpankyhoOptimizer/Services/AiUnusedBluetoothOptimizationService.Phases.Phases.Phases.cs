using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiUnusedBluetoothOptimizationService
{

    private string? TickBluetoothDisablePhasePhase(Ownership? owner, ServiceController service)
    {
        if (service.Status == ServiceControllerStatus.Running)
        {
            if (!service.CanStop || service.DependentServices.Any(
                item => item.Status == ServiceControllerStatus.Running))
                throw new InvalidOperationException("Bluetooth service is being used.");
            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped,
                TimeSpan.FromSeconds(12));
        }
        if (ServiceSafetyService.ReadStartType(ServiceName) != 4 &&
            !NativeCore.ChangeServiceStartType(ServiceName, 4, out int error))
            throw new System.ComponentModel.Win32Exception(error,
                "Bluetooth automatic startup disable failed");
        service.Refresh();
        if (ServiceSafetyService.ReadStartType(ServiceName) != 4 ||
            service.Status != ServiceControllerStatus.Stopped)
            throw new IOException("Bluetooth stop/disabled read-back failed");
        AtomicFileService.WriteText(JournalPath,
            JsonSerializer.Serialize(owner with { Applied = true }));
        IsManaged = true;
        LastError = "";
        return "Bluetooth Support Service stopped, Disabled startup verified";
    }
}
