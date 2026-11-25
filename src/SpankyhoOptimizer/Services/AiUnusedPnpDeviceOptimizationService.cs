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
internal sealed class AiUnusedPnpDeviceOptimizationService
{
    private const string AllowedIntelBluetoothUsbPrefix = @"USB\VID_8087&PID_";
    private sealed record Ownership(string InstanceId, bool Applied = false,
        bool Suppressed = false);
    private sealed record Device(string InstanceId, int ProblemCode);

    private static readonly string JournalPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-unused-pnp-ownership.json");
    private DateTime _nextProbeUtc = DateTime.MinValue;
    private DateTime _nextConsentUtc = DateTime.MinValue;
    private bool _userConsent;

    internal bool IsManaged { get; private set; }
    internal string LastError { get; private set; } = "";

    private bool UserOptedIn()
    {
        DateTime now = DateTime.UtcNow;
        if (_nextConsentUtc > now && now > _nextConsentUtc.AddMinutes(-2))
            return _userConsent;
        _nextConsentUtc = now.AddSeconds(15);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\SpankyhoOptimizer\AI");
            _userConsent = key?.GetValue("DisableUnusedDevices") is int v && v == 1;
        }
        catch { _userConsent = false; }
        return _userConsent;
    }

    internal async Task<string?> TickAsync(bool aiAllowed, bool bluetoothOwned,
        CancellationToken token)
    {
        bool enabled = aiAllowed && UserOptedIn() && bluetoothOwned;
        DateTime now = DateTime.UtcNow;
        if (enabled && now < _nextProbeUtc && now > _nextProbeUtc.AddMinutes(-4))
            return null;
        _nextProbeUtc = now.AddMinutes(3);
        if (!enabled && !File.Exists(JournalPath))
        {
            IsManaged = false;
            LastError = "";
            return null;
        }

        try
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
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            IsManaged = false;
            LastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "Device Manager optional PnP optimization failed", ex);
            return null;
        }
    }

    private static bool IsAllowedInstanceId(string? id)
    {
        // Support another Intel USB Bluetooth hardware revision after a
        // radio replacement without authorizing an unrelated USB device.
        // PnPClass=Bluetooth and manufacturer=Intel are independently
        // required before any native /disable-device write.
        if (id is not { Length: > 27 and < 256 } ||
            !id.StartsWith(AllowedIntelBluetoothUsbPrefix,
                StringComparison.OrdinalIgnoreCase) ||
            id.Any(char.IsControl) || id.Contains('"'))
            return false;
        int pidStart = AllowedIntelBluetoothUsbPrefix.Length;
        if (id.Length <= pidStart + 5 || id[pidStart + 4] != '\\')
            return false;
        for (int i = pidStart; i < pidStart + 4; i++)
            if (!Uri.IsHexDigit(id[i])) return false;
        return true;
    }

    private static Device? FindEligibleBluetoothAdapter()
    {
        IReadOnlyList<DeviceInfo>? devices = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth");
        if (devices == null)
            throw new IOException("NativeCore PnP inventory unavailable; Bluetooth mutation blocked");
        DeviceInfo[] eligible = devices.Where(item =>
            item.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) &&
            IsAllowedInstanceId(item.InstanceId) &&
            item.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase)).ToArray();
        return eligible.Length == 1
            ? new Device(eligible[0].InstanceId, eligible[0].ProblemCode)
            : null; // No ambiguous radio.
    }

    private static Device? ReadOne(string instanceId)
    {
        if (!IsAllowedInstanceId(instanceId)) return null;
        IReadOnlyList<DeviceInfo>? devices = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth");
        if (devices == null)
            throw new IOException("NativeCore PnP read-back unavailable; mutation blocked");
        DeviceInfo? device = devices.FirstOrDefault(item =>
            item.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase) &&
            item.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase));
        return device == null ? null : new Device(instanceId, device.ProblemCode);
    }

    private static bool HasAnyActiveBluetoothChild()
    {
        IReadOnlyList<DeviceInfo>? devices = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth");
        if (devices == null)
            throw new IOException("NativeCore Bluetooth child inventory unavailable; mutation blocked");
        return devices.Any(device => device.ProblemCode == 0 &&
            (device.InstanceId.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) ||
             device.InstanceId.StartsWith("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase) ||
             device.InstanceId.StartsWith("BTHHFENUM", StringComparison.OrdinalIgnoreCase) ||
             device.InstanceId.StartsWith("BTHHID", StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task ChangeAsync(string instanceId, bool enable,
        CancellationToken token)
    {
        if (!IsAllowedInstanceId(instanceId))
            throw new InvalidOperationException("Device Manager mutation not allowlisted");
        token.ThrowIfCancellationRequested();
        if (WorkerExecutionContext.IsWorker)
            throw new InvalidOperationException("PnP mutation must be dispatched by the unelevated controller to FanAgent");
        await WorkerClientService.RunAsync<WorkerAck>("intel-bluetooth-device-state",
            WorkerPayloads.Encode(new IntelBluetoothDeviceStateRequest(instanceId, enable)),
            TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
    }
}
