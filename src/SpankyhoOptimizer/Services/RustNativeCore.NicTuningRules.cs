using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint NicTuningRulesAbi = 0x000D8C00;

    [StructLayout(LayoutKind.Sequential)]
    internal struct NicLinkClassificationNative
    {
        public byte RssState;
        public byte RssEnabled;
        public byte RscState;
        public byte RscIpv4Enabled;
        public byte RscIpv6Enabled;
        public byte SelectiveSuspendState;
        public byte SelectiveSuspendValue;
        public byte Reserved;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_nic_decode_green_ethernet_value(
        [MarshalAs(UnmanagedType.LPWStr)] string? raw);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_nic_is_readback_target(
        [MarshalAs(UnmanagedType.LPWStr)] string displayName);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_nic_select_toggle_target(
        [MarshalAs(UnmanagedType.LPWStr)] string validValuesNl,
        byte enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_nic_select_green_ethernet_disabled_index(
        [MarshalAs(UnmanagedType.LPWStr)] string displayValuesNl,
        [MarshalAs(UnmanagedType.LPWStr)] string registryValuesNl,
        uint count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nic_classify_link_states(
        int rssCode,
        int rscIpv4Code,
        int rscIpv6Code,
        int selectiveCode,
        out NicLinkClassificationNative classification);

    internal static bool TryDecodeGreenEthernetValue(string? raw, out string? decoded)
    {
        decoded = null;
        if (!IsAvailable || Version < NicTuningRulesAbi) return false;
        try
        {
            int rc = spanky_nic_decode_green_ethernet_value(raw);
            decoded = rc switch
            {
                0 => "Disabled",
                1 => "Enabled",
                _ => null
            };
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIsNicReadbackTarget(string displayName, out bool matched)
    {
        matched = false;
        if (displayName is null || !IsAvailable || Version < NicTuningRulesAbi) return false;
        try
        {
            int rc = spanky_nic_is_readback_target(displayName);
            if (rc < 0) return false;
            matched = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySelectNicToggleTarget(string[] validValues, bool enabled, out string? target)
    {
        target = null;
        if (validValues is null || !IsAvailable || Version < NicTuningRulesAbi) return false;
        // Avoid ambiguity if any option contains '\n'.
        foreach (string v in validValues)
            if (v is null || v.IndexOf('\n') >= 0) return false;
        try
        {
            string joined = string.Join('\n', validValues);
            int idx = spanky_nic_select_toggle_target(joined, (byte)(enabled ? 1 : 0));
            if (idx == -2) return false;
            if (idx >= 0 && idx < validValues.Length)
                target = validValues[idx];
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySelectGreenEthernetDisabledIndex(
        string[]? displayValues,
        string[]? registryValues,
        out int resultCode)
    {
        resultCode = -2;
        if (!IsAvailable || Version < NicTuningRulesAbi) return false;
        if (displayValues is null || registryValues is null ||
            displayValues.Length == 0 || displayValues.Length != registryValues.Length)
        {
            resultCode = -2;
            return true;
        }
        foreach (string v in displayValues)
            if (v is null || v.IndexOf('\n') >= 0) return false;
        foreach (string v in registryValues)
            if (v is null || v.IndexOf('\n') >= 0) return false;
        try
        {
            resultCode = spanky_nic_select_green_ethernet_disabled_index(
                string.Join('\n', displayValues),
                string.Join('\n', registryValues),
                (uint)displayValues.Length);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryClassifyNicLinkStates(
        int rssCode,
        int rscIpv4Code,
        int rscIpv6Code,
        int selectiveCode,
        out NicLinkClassificationNative classification)
    {
        classification = default;
        if (!IsAvailable || Version < NicTuningRulesAbi) return false;
        try
        {
            return spanky_nic_classify_link_states(
                rssCode, rscIpv4Code, rscIpv6Code, selectiveCode, out classification) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
