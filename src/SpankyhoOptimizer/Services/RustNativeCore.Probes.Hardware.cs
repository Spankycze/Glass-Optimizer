using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    private static bool? TriState(int value) => value switch { 1 => true, 0 => false, _ => null };

    /// Memory Compression switch as the PS_MMAgent provider reports it.
    /// `null` means the state is unresolved, which is not the same as disabled.
    internal static bool? TryGetMemoryCompressionState()
    {
        if (!IsAvailable) return null;
        try
        {
            return TriState(spanky_get_memory_compression_state());
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Whether a CIM namespace answers a connect attempt. `null` means the
    /// probe itself could not run, so the caller must not treat it as missing.
    internal static bool? TryIsCimNamespaceAvailable(string namespacePath)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(namespacePath)) return null;
        try
        {
            return TriState(spanky_is_cim_namespace_available(namespacePath));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Disabled `ms_tcpip6` / `ms_pacer` bindings offered by the binding repair.
    /// `null` means the read failed; an empty list means nothing needs repair.
    internal static IReadOnlyList<(string Name, string ComponentId)>? TryGetDisabledBindings()
    {
        if (!IsAvailable) return null;
        try
        {
            string? text = ReadCimRows((buffer, capacity) => spanky_get_disabled_bindings_utf8(buffer, capacity));
            return text is null ? null : ParseDisabledBindings(text);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Link settings for one adapter. `-3` is a provider-rejected query, `-2` a
    /// class without a row, `-1` an unreadable property; `null` means the whole
    /// read did not run, which is not the same as the adapter being absent.
    internal static (int MediaConnectState, int Rss, int RscIpv4, int RscIpv6, int SelectiveSuspend)?
        TryGetNicLinkSettings(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            string? text = ReadCimRows(
                (buffer, capacity) => spanky_get_nic_link_settings_utf8(adapterName, buffer, capacity));
            if (text is null || text.Length == 0) return null;
            string[] fields = text.TrimEnd('\n').TrimEnd('\r').Split('\t');
            if (fields.Length != 5) return null;
            int[] value = new int[5];
            for (int i = 0; i < 5; i++)
                if (!int.TryParse(fields[i], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out value[i]) || value[i] < -3)
                    return null;
            return (value[0], value[1], value[2], value[3], value[4]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// `MediaConnectState` for one adapter, re-read on every call because the
    /// link wait must observe the transition to Up. `null` means the read did
    /// not run, which is not the same as the link being down.
    internal static int? TryGetNicMediaConnectState(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            int state = spanky_get_nic_media_connect_state(adapterName);
            return state == -4 ? null : state;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Advanced driver properties for one adapter as native TSV rows. `null`
    /// means the read cannot be trusted; an empty string is the honest answer
    /// that the adapter publishes no advanced properties at all.
    internal static string? TryGetNicAdvancedProperties(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_get_nic_advanced_properties_utf8(adapterName, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // HID discovery is an enumeration of device interfaces, not a query, but it
    // shares the two-step ABI: empty answer means no matching interface and null
    // means the enumeration itself could not be trusted.
    internal static string? TryFindHidControllerPath(ushort vendorId, ushort productId)
    {
        if (!IsAvailable) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_find_hid_controller_path_utf8(vendorId, productId, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // One SL-Infinity tachometer transaction on the handle the caller keeps
    // open. 1 fills four RPMs, 2..=7 name which refusal the caller must report
    // in its own words, and -1 means this build has no native HID read so the
    // caller still has its own transaction. The native side writes four 32-bit
    // words, which is exactly the int[] layout.
    internal static int TryLianLiReadFanRpms(nint handle, int[] rpms, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || rpms.Length < 4) return -1;
        try
        {
            return spanky_lianli_read_fan_rpms(handle, rpms, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    // NVML is optional: the native side owns the probe cooldown, the cached
    // device handle and the stale-handle recovery, so a 0 answer is final and
    // must not start a second, independent initialization.
    internal static int TryReadNvmlUtilization(out uint gpuPercent)
    {
        gpuPercent = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_utilization(out gpuPercent);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryReadNvmlTemperature(out uint celsius)
    {
        celsius = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_temperature(out celsius);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static void TryShutdownNvml()
    {
        if (!IsAvailable) return;
        try
        {
            spanky_shutdown_nvml();
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }
}
