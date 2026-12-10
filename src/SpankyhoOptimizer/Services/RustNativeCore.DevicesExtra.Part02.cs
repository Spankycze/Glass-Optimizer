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
    // wevtutil el is a child process whose whole output is text, so a locale or
    // layout change can stop the parse while the channels stay registered. One
    // EvtOpenChannelEnum pass answers the same question; null is no verdict and
    // keeps the caller on the process fallback instead of inventing an empty
    // channel list, which a maintenance action would read as "already clear".
    internal static IReadOnlyList<string>? TryGetEventLogChannels()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_event_log_channels_utf8(buffer, capacity),
                    ref _eventLogChannelsHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string channel = raw.TrimEnd('\r');
                if (channel.Length == 0 || channel.Length > 256) return null;
                if (channel.Contains('\t') || channel.Contains('\r') || channel.Contains('\0')) return null;
                result.Add(channel);
            }
            if (result.Count == 0) return null;
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static WindowsUpdateErrorSummary? TryGetWindowsUpdateErrors()
    {
        if (!IsAvailable || Version < WindowsUpdateErrorsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_windows_update_errors_utf8,
                    ref _windowsUpdateErrorsHint, 256 * 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            int separator = text.IndexOf('\n');
            if (separator <= 0 ||
                !int.TryParse(text.AsSpan(0, separator), out int count) || count is < 0 or > 80)
                return null;
            return new WindowsUpdateErrorSummary(count, text[(separator + 1)..]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryClearEventLogChannel(string? channel, out int code)
    {
        code = -1;
        if (!IsAvailable || Version < EventLogClearAbi) return false;
        if (string.IsNullOrEmpty(channel)) return false;
        try
        {
            code = spanky_clear_event_log(channel);
            return code != -1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // pnputil /enum-devices /disconnected costs a child process on every read
    // and its text layout is locale dependent, so the filter parse can silently
    // stop matching while the devices remain. One SetupAPI pass over the present
    // and all-devnode sets answers the same question; null keeps the caller on
    // the process fallback instead of inventing an empty device list.
    internal static IReadOnlyList<string>? TryGetDisconnectedDevices(string? classFilter)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_disconnected_devices_utf8(classFilter, buffer, capacity),
                    ref _disconnectedDevicesHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string id = raw.TrimEnd('\r');
                if (!id.Contains('\\') || id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                result.Add(id);
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    public static bool TryRemoveDisconnectedUsbHidDevice(string instanceId, out int error)
    {
        error = -1;
        if (!IsAvailable) return false;
        try
        {
            int result = spanky_remove_disconnected_usb_hid_device(instanceId);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The full inventory walk is bounded by a flag the native loop reads once
    // per device, so a caller that abandons the read does not need a child
    // process to kill: the walk stops by itself and reports no verdict.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDriverInventory(
        CancellationToken token = default)
    {
        if (!IsAvailable || Version < DriverInventoryCancelAbi) return null;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_driver_inventory_utf8(cancelAddress, buffer, capacity),
                ref _driverInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    // A single GPU name or disk-driver map must not rebuild driver metadata for
    // every present device, so the same rows are read through a class filter.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDeviceInventory(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < RowCategoryAbi) return null;
        try
        {
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetPresentDevicesByClass(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < RowCategoryAbi) return null;
        try
        {
            var rows = ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token, useInstanceIdForMissingName: false);
            if (rows is null) return null;
            return rows.Select(row => new DeviceInfo(row.Item1, row.Item3, row.Item2,
                Present: true, row.Item4, row.Item10)).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }
}
