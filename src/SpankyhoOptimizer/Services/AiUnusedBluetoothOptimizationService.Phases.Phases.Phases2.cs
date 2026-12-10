using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiUnusedBluetoothOptimizationService
{

    private (bool Handled, string? Result) TickBluetoothRestorePhasePhase(bool enabled, Ownership? owner, int startMode, ServiceController service)
    {
        if (!enabled)
        {
            if (owner == null) return (true, null);
            // A user's or Windows' explicit SCM override takes precedence.
            if (startMode != 4)
            {
                File.Delete(JournalPath);
                IsManaged = false;
                LastError = "";
                return (true, "Bluetooth service: external startup setting preserved");
            }
            if (!NativeCore.ChangeServiceStartType(ServiceName,
                (uint)owner.OriginalStart, out int restoreError))
                throw new System.ComponentModel.Win32Exception(
                    restoreError, "Bluetooth original startup restore failed");
            if (owner.WasRunning && service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running,
                    TimeSpan.FromSeconds(12));
            }
            service.Refresh();
            if (ServiceSafetyService.ReadStartType(ServiceName) != owner.OriginalStart ||
                (owner.WasRunning && service.Status != ServiceControllerStatus.Running))
                throw new IOException("Bluetooth service restore read-back failed");
            File.Delete(JournalPath);
            IsManaged = false;
            LastError = "";
            return (true, "Bluetooth service: prior state restored");
        }

        if (startMode == 4 && service.Status == ServiceControllerStatus.Stopped)
        {
            if (owner is { Applied: false })
                AtomicFileService.WriteText(JournalPath,
                    JsonSerializer.Serialize(owner with { Applied = true }));
            IsManaged = owner != null;
            LastError = "";
            return (true, null);
        }
        // A confirmed previous AI mutation was manually overridden.
        // An unapplied write-ahead intent, however, may be retried after
        // a process crash without claiming an external override.
        if (owner is { Applied: true } && startMode != 4)
        {
            AtomicFileService.WriteText(JournalPath,
                JsonSerializer.Serialize(owner with { Suppressed = true }));
            IsManaged = false;
            LastError = "";
            return (true, "Bluetooth service: external override respected");
        }
        return (false, null);
    }
}

