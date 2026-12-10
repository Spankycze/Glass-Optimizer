using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiUnusedLocationOptimizationService
{

    private string? TickLocationDisablePhasePhase(Ownership? owner, ServiceController service)
    {
        if (service.Status == ServiceControllerStatus.Running)
        {
            if (!service.CanStop || service.DependentServices.Any(
                s => s.Status == ServiceControllerStatus.Running))
                return null;
            if (!LocationGloballyDenied()) return null;
            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped,
                TimeSpan.FromSeconds(12));
        }
        // Check user consent AGAIN before disabling automatic startup.
        if (!LocationGloballyDenied()) return null;
        if (ServiceSafetyService.ReadStartType(ServiceName) != 4 &&
            !NativeCore.ChangeServiceStartType(ServiceName, 4, out int error))
            throw new System.ComponentModel.Win32Exception(error,
                "Disable user-denied lfsvc startup");
        service.Refresh();
        if (ServiceSafetyService.ReadStartType(ServiceName) != 4 ||
            service.Status != ServiceControllerStatus.Stopped)
            throw new IOException("Native lfsvc disable readback failed");
        AtomicFileService.WriteText(JournalPath,
            JsonSerializer.Serialize(owner with { Applied = true }));
        IsManaged = true;
        LastError = "";
        return "Geolocation: location Deny in both hives; lfsvc Stopped/Disabled";
    }
}
