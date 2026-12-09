// Device, USB and installed-app inventory.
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
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_set_intel_bluetooth_device_state(string instanceId, uint enable);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_present_devices_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_disconnected_usb_hid_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_event_log_channels_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_windows_update_errors_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_clear_event_log(string channel);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_disconnected_devices_utf8(
        string? deviceClass, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_remove_disconnected_usb_hid_device(string instanceId);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_driver_inventory_utf8(
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_device_inventory_utf8(string deviceClass, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_classify_installed_app(
        [MarshalAs(UnmanagedType.LPWStr)] string packageName);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_installed_app_rows_utf8(
        int includeDetails, nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_find_installed_package_utf8(
        string fullName, int allUsers, int includeDetails, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_resolve_installed_app_logo_utf8(
        string root, string relative, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_classify_interrupt_device_utf8(
        string? deviceClass, string? friendlyName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_pnp_coverage_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_driver_status_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_wmi_events_start(string scope, string query, nint indication);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_wmi_events_stop();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_wmi_events_last_status();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_device_instance_id_is_bus_enumeration(string instanceId);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_bcd_setting_line_present(string output, string name);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_read_driver_registry_dword(SafeRegistryHandle key, string valueName, out int value);
}
