using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

// Autonomous Device Manager support, deliberately limited to explicitly
// unnecessary, positively identified optional PnP devices. An absent/Unknown
// device is NOT unused: never disable ghost HID, storage, network or display.
internal sealed partial class AiUnusedPnpDeviceOptimizationService
{

    private (bool Handled, string? Result, bool Enabled) TickPnpGatePhase(bool aiAllowed, bool bluetoothOwned)
    {
        bool enabled = aiAllowed && UserOptedIn() && bluetoothOwned;
        DateTime now = DateTime.UtcNow;
        if (enabled && now < _nextProbeUtc && now > _nextProbeUtc.AddMinutes(-4))
            return (true, null, enabled);
        _nextProbeUtc = now.AddMinutes(3);
        if (!enabled && !File.Exists(JournalPath))
        {
            IsManaged = false;
            LastError = "";
            return (true, null, enabled);
        }
        return (false, null, enabled);
    }

    private async Task<string?> TickPnpMainPhaseAsync(bool enabled, CancellationToken token)
    {
            token.ThrowIfCancellationRequested();
            Ownership? owner = File.Exists(JournalPath)
                ? JsonSerializer.Deserialize<Ownership>(File.ReadAllText(JournalPath))
                    ?? throw new InvalidDataException("PnP ownership journal is unreadable")
                : null;
            if (owner != null && !IsAllowedInstanceId(owner.InstanceId))
                throw new InvalidDataException("PnP journal contains disallowed hardware");

            // Manual re-enable is authoritative until preference is toggled
            // OFF and ON again. Do not fight an explicit Device Manager change.
            if (owner is { Suppressed: true })
            {
                if (!enabled) File.Delete(JournalPath);
                IsManaged = false;
                LastError = "";
                return null;
            }

            if (!enabled)
            {
                if (owner == null) return null;
                Device? oldDevice = ReadOne(owner.InstanceId);
                if (oldDevice?.ProblemCode == 22)
                {
                    await ChangeAsync(owner.InstanceId, enable: true, token);
                    Device? restored = ReadOne(owner.InstanceId);
                    if (restored?.ProblemCode != 0)
                        throw new IOException("Device Manager enable read-back was not OK");
                }
                else if (oldDevice == null || oldDevice.ProblemCode != 0)
                    throw new IOException("Device Manager device unavailable: retain ownership for recovery");
                File.Delete(JournalPath);
                IsManaged = false;
                LastError = "";
                return "Device Manager: original Intel Bluetooth adapter enabled";
            }

            Device? device = owner != null
                ? ReadOne(owner.InstanceId) : FindEligibleBluetoothAdapter();

            if (owner is { Applied: true })
            {
                if (device?.ProblemCode == 22)
                {
                    IsManaged = true;
                    LastError = "";
                    return null;
                }
                if (device?.ProblemCode == 0)
                {
                    AtomicFileService.WriteText(JournalPath,
                        JsonSerializer.Serialize(owner with { Suppressed = true }));
                    IsManaged = false;
                    LastError = "";
                    return "Device Manager: manually re-enabled adapter respected";
                }
                throw new IOException("Owned Device Manager adapter cannot be identified");
            }

            if (device?.ProblemCode == 22)
            {
                // A crash may have occurred after native disable and before
                // WAL Applied=true. Recover only OUR exact pending instance.
                if (owner is { Applied: false })
                {
                    AtomicFileService.WriteText(JournalPath,
                        JsonSerializer.Serialize(owner with { Applied = true }));
                    IsManaged = true;
                    LastError = "";
                    return "Device Manager: interrupted Bluetooth ownership recovered";
                }
                return null; // Already disabled by someone else; never own it.
            }
            if (device?.ProblemCode != 0)
                return null; // No present, normally working allowlisted device.

            if (HasAnyActiveBluetoothChild())
                return null; // Never remove active BT HID/audio/paired connection.

            if (owner == null)
            {
                owner = new Ownership(device.InstanceId);
                AtomicFileService.WriteText(JournalPath, JsonSerializer.Serialize(owner));
            }

            await ChangeAsync(owner.InstanceId, enable: false, token);
            if (ReadOne(owner.InstanceId)?.ProblemCode != 22)
                throw new IOException("Device Manager disable read-back was not Code 22");
            AtomicFileService.WriteText(JournalPath,
                JsonSerializer.Serialize(owner with { Applied = true }));
            IsManaged = true;
            LastError = "";
            return "Device Manager: unused Intel Bluetooth adapter Disabled (PnP read-back)";
    }
}

