using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class UsbHidInventoryService
{

    private static async Task<IReadOnlyList<UsbHidDeviceInfo>> LoadDevicesPhaseAsync(CancellationToken token)
    {
            var items = await Task.Run(() =>
            {
                // NativeCore is authoritative for this read-only inventory.
                // A missing snapshot is not an empty device list and must not
                // trigger a managed/WMI fallback.
                var native = RustNativeCore.TryGetUsbHidDeviceCandidates();
                if (native is null)
                {
                    LogService.Info("usb", "USB_HID_PROVIDER provider=NativeCore unavailable");
                    throw new InvalidOperationException("NativeCore PnP inventory is unavailable.");
                }

                var result = native
                    .Where(x => IsUsbHid(x.InstanceId, x.Class, x.FriendlyName))
                    .Select(x => new UsbHidDeviceInfo(
                        x.InstanceId,
                        string.IsNullOrWhiteSpace(x.FriendlyName) ? x.InstanceId : x.FriendlyName,
                        x.Class,
                        string.IsNullOrWhiteSpace(x.Manufacturer) ? "Unknown" : x.Manufacturer,
                        x.ProblemCode == 0 ? "OK" : "Error",
                        x.ProblemCode,
                        IsControllerOrHub(x.Class, x.FriendlyName)))
                    .GroupBy(x => x.DeviceId, StringComparer.OrdinalIgnoreCase)
                    .Select(x => x.First())
                    .OrderByDescending(x => x.IsControllerOrHub)
                    .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();

                LogService.Info("usb", $"USB_HID_PROVIDER provider=NativeCore devices={result.Length}");
                return (IReadOnlyList<UsbHidDeviceInfo>)result;
            }, token).ConfigureAwait(false);

            lock (Gate)
            {
                _cache = items;
                _cacheAt = DateTime.UtcNow;
                _flight = null;
            }

            LogService.Info("usb", $"USB_HID_INVENTORY_OK devices={items.Count} controllers={items.Count(x => x.IsControllerOrHub)} errors={items.Count(x => x.ErrorCode != 0)}");
            return items;
    }
}

