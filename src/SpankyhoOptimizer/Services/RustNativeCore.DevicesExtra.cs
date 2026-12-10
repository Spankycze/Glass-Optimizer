using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    public static IReadOnlyList<DeviceInfo>? TryGetPresentDevices()
    {
        if (!IsAvailable) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_present_devices_utf8(buffer, capacity),
            ref _presentDevicesHint, allowEmpty: false);
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetUsbHidDeviceCandidates()
    {
        if (!IsAvailable || Version < PresentDeviceCandidateAbi) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_usb_hid_device_candidates_utf8(buffer, capacity),
            ref _usbHidDeviceCandidatesHint, allowEmpty: true);
    }

    internal static (int total, int enabled)? TryGetUsbHidPowerCounts()
    {
        if (!IsAvailable || Version < UsbHidPowerAbi) return null;
        try
        {
            if (spanky_get_usb_hid_power_counts(out uint total, out uint enabled) != 1 ||
                total > int.MaxValue || enabled > total)
                return null;
            return ((int)total, (int)enabled);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<DeviceInfo>? ReadPresentDevices(
        Func<nint, nuint, nint> read, ref int hintBytes, bool allowEmpty)
    {
        try
        {
            if (!TryReadUtf8Snapshot(read, ref hintBytes, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            var list = new List<DeviceInfo>(256);
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Split('\t');
                if (p.Length != 5 || !int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int problemCode)) return null;
                list.Add(new DeviceInfo(p[0], p[1], p[2], Present: true,
                    string.IsNullOrWhiteSpace(p[3]) ? "Unknown" : p[3], problemCode));
            }
            return list.Count == 0 && !allowEmpty ? null : list;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    public static IReadOnlyList<string>? TryGetDisconnectedUsbHidDeviceIds()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_disconnected_usb_hid_utf8(buffer, capacity),
                    ref _disconnectedUsbHidHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<string>();
                foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string id = raw.TrimEnd('\r');
                    if (!id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)) return null;
                    if (id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                    result.Add(id);
                }
                return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }


    internal readonly record struct WindowsUpdateErrorSummary(int Count, string LastError);


    // The channel list was one enumerator but clearing stayed one child process
    // per channel, so a sweep over the registered channels cost hundreds of
    // launches. `EvtClearLog` with no session and no backup file is exactly what
    // `wevtutil cl` calls, so the Win32 code answers with the verdict the exit
    // code used to carry. False means NativeCore did not answer at all and the
    // caller keeps its process fallback.
    private const uint EventLogClearAbi = 0x000D3100;


    // The Debloater group of a package is decided from its name alone, and the
    // rows that carry the name are already enumerated, so the label is answered
    // natively. Its floor is the shared RowCategoryAbi beside the driver
    // classifier. `System` is not answered: it is the protection verdict, and a
    // protection rule must stay readable in the managed caller that enforces it.
}
