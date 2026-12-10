using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

// One explicitly user-authorized, reversible Windows Bluetooth service opt-out.
// Never disable the Intel radio's PnP driver or attached HID/audio peripherals.
// Runs on the existing elevated FanAgent tick, without an added UI/scheduler.
internal sealed partial class AiUnusedBluetoothOptimizationService
{

    private (bool Handled, Ownership? Owner, ServiceController Service, int StartMode) TickBluetoothSetupPhase(bool enabled)
    {
        Ownership? owner = File.Exists(JournalPath)
            ? JsonSerializer.Deserialize<Ownership>(File.ReadAllText(JournalPath))
                ?? throw new InvalidDataException("Bluetooth service ownership journal is invalid.")
            : null;
        if (owner != null && owner.OriginalStart is not (2 or 3))
            throw new InvalidDataException("Bluetooth original start type is invalid.");

        // Once the user or Windows has explicitly re-enabled Bluetooth,
        // keep a suppression record rather than forgetting ownership and
        // disabling it again 45 seconds later. Clearing preference to 0
        // clears the suppression so a future explicit opt-in can retry.
        if (owner is { Suppressed: true })
        {
            if (!enabled)
                File.Delete(JournalPath);
            IsManaged = false;
            LastError = "";
            return (true, owner, null!, 0);
        }

        int startMode = ServiceSafetyService.ReadStartType(ServiceName)
            ?? throw new InvalidOperationException("Windows Bluetooth Support Service is missing.");
        var service = new ServiceController(ServiceName);
        service.Refresh();
        if (service.Status is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped))
            return (true, owner, service, startMode);
        return (false, owner, service, startMode);
    }

    private (bool Handled, string? Result) TickBluetoothRestorePhase(bool enabled, Ownership? owner, int startMode, ServiceController service)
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

    private string? TickBluetoothDisablePhase(Ownership? owner, int startMode, ServiceController service)
    {
        if (startMode == 4 && service.Status == ServiceControllerStatus.Running)
        {
            // It was started externally with Disabled startup; preserve it
            // without fighting the current user's active Bluetooth usage.
            if (owner is { Applied: true })
                AtomicFileService.WriteText(JournalPath,
                    JsonSerializer.Serialize(owner with { Suppressed = true }));
            IsManaged = false;
            LastError = "";
            return null;
        }

        if (owner == null)
        {
            if (startMode is not (2 or 3))
                throw new InvalidOperationException("Nonstandard Bluetooth start mode.");

            // Only the authentic built-in bthserv DLL can be managed.
            using var registry = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\bthserv\Parameters");
            string image = Environment.ExpandEnvironmentVariables(
                Convert.ToString(registry?.GetValue("ServiceDll")) ?? "");
            string expected = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "bthserv.dll");
            if (!string.Equals(Path.GetFullPath(image), expected,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Bluetooth service DLL identity differs.");

            if (HasActiveBluetoothPeripherals())
            {
                LastError = "Active Bluetooth peripheral found; service unchanged";
                return null;
            }
            if (service.Status == ServiceControllerStatus.Running &&
                (!service.CanStop || service.DependentServices.Any(
                    item => item.Status == ServiceControllerStatus.Running)))
                throw new InvalidOperationException("Bluetooth service has active dependents.");
            owner = new Ownership(startMode,
                service.Status == ServiceControllerStatus.Running);

            // Write-ahead owner journal before touching the native SCM.
            AtomicFileService.WriteText(JournalPath, JsonSerializer.Serialize(owner));
        }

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

