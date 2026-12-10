using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record UsbHidDeviceInfo(
    string DeviceId,
    string Name,
    string PnpClass,
    string Manufacturer,
    string Status,
    int ErrorCode,
    bool IsControllerOrHub);

public sealed record UsbHidPowerSnapshot(
    bool? SelectiveSuspendDisabled,
    int RegistryDeviceParameters,
    int RegistryPowerSavingEnabled)
{
    public int RegistryPowerSavingDisabled => Math.Max(0, RegistryDeviceParameters - RegistryPowerSavingEnabled);
}

public static partial class UsbHidInventoryService
{
    private static readonly object Gate = new();
    private static IReadOnlyList<UsbHidDeviceInfo>? _cache;
    private static DateTime _cacheAt;
    private static Task<IReadOnlyList<UsbHidDeviceInfo>>? _flight;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public static Task<IReadOnlyList<UsbHidDeviceInfo>> GetDevicesAsync(bool force = false, CancellationToken token = default)
    {
        lock (Gate)
        {
            if (!force && _cache != null && DateTime.UtcNow - _cacheAt < CacheTtl)
                return Task.FromResult(_cache);
            if (!force && _flight != null && !_flight.IsCompleted)
                return _flight;

            _flight = LoadDevicesAsync(token);
            return _flight;
        }
    }

    public static void Invalidate()
    {
        lock (Gate)
        {
            _cache = null;
            _cacheAt = default;
        }
    }

    private static async Task<IReadOnlyList<UsbHidDeviceInfo>> LoadDevicesAsync(CancellationToken token)
    {
        try
        {
            return await LoadDevicesPhaseAsync(token);
        }
        catch
        {
            lock (Gate) _flight = null;
            throw;
        }
    }

    public static async Task<UsbHidPowerSnapshot> GetPowerSnapshotAsync(CancellationToken token = default)
    {
        var powerTask = WindowsActions.GetUsbSelectiveSuspendDisabledAsync(token);
        var registryTask = Task.Run(() =>
        {
            var native = RustNativeCore.TryGetUsbHidPowerCounts();
            return native ?? ReadRegistryPowerState();
        }, token);

        bool? disabled = await powerTask.ConfigureAwait(false);
        var registry = await registryTask.ConfigureAwait(false);

        return new UsbHidPowerSnapshot(disabled, registry.total, registry.enabled);
    }

    private static (int total, int enabled) ReadRegistryPowerState()
    {
        return ReadRegistryPowerStatePhase();
    }

    private static bool IsUsbHid(string id, string cls, string name)
    {
        if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase))
            return true;

        return cls.Equals("USB", StringComparison.OrdinalIgnoreCase) ||
               cls.Equals("HIDClass", StringComparison.OrdinalIgnoreCase) ||
               cls.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ||
               cls.Equals("Mouse", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("HID", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsControllerOrHub(string cls, string name)
    {
        string x = cls + " " + name;
        return x.Contains("Host Controller", StringComparison.OrdinalIgnoreCase) ||
               x.Contains("Root Hub", StringComparison.OrdinalIgnoreCase) ||
               x.Contains("USB Hub", StringComparison.OrdinalIgnoreCase) ||
               x.Contains("Generic USB Hub", StringComparison.OrdinalIgnoreCase) ||
               x.Contains("Controller", StringComparison.OrdinalIgnoreCase);
    }
}
