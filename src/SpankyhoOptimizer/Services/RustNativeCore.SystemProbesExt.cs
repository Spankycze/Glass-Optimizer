using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint SystemProbesExtAbi = 0x000D8B00;

    [StructLayout(LayoutKind.Sequential)]
    internal struct UserPathProbeNative
    {
        public int Duplicates;
        public int Empty;
        public int Missing;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CmdAutorunProbeNative
    {
        public byte BothSet;
        public byte UserCustomNonClink;
        public byte Reserved0;
        public byte Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct InterruptDeviceProbeNative
    {
        public byte HasMsi;
        public byte MsiSupported;
        public byte HasDevicePolicy;
        public byte HasExplicitMask;
        public int DevicePolicy;
        public int MaskKind;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PciInterruptSummaryNative
    {
        public uint PciInstances;
        public uint MsiEnabledCount;
        public uint MsiDisabledCount;
        public uint AffinityPolicyCount;
        public uint ExplicitMaskCount;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_shell_health_probe_user_path(out UserPathProbeNative probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_shell_health_probe_cmd_autorun(out CmdAutorunProbeNative probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_context_menu_probe_entries(out uint mask);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_context_menu_hkcu_subkey_exists(
        [MarshalAs(UnmanagedType.LPWStr)] string subkey);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_context_menu_is_handler_enabled(
        [MarshalAs(UnmanagedType.LPWStr)] string clsid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_interrupt_probe_device(
        [MarshalAs(UnmanagedType.LPWStr)] string instanceId,
        out InterruptDeviceProbeNative probe,
        [Out] byte[]? maskUtf8,
        nuint maskCapacity,
        out nuint maskLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_interrupt_scan_pci_summary(out PciInterruptSummaryNative summary);

    internal static bool TryProbeShellUserPath(out int duplicates, out int empty, out int missing)
    {
        duplicates = empty = missing = 0;
        if (!IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            if (spanky_shell_health_probe_user_path(out var probe) != 1) return false;
            duplicates = probe.Duplicates;
            empty = probe.Empty;
            missing = probe.Missing;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryProbeShellCmdAutorun(out bool bothSet, out bool userCustomNonClink)
    {
        bothSet = false;
        userCustomNonClink = false;
        if (!IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            if (spanky_shell_health_probe_cmd_autorun(out var probe) != 1) return false;
            bothSet = probe.BothSet != 0;
            userCustomNonClink = probe.UserCustomNonClink != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryProbeContextMenuEntries(out uint mask)
    {
        mask = 0;
        if (!IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            return spanky_context_menu_probe_entries(out mask) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryContextMenuHkcuSubkeyExists(string subkey, out bool exists)
    {
        exists = false;
        if (string.IsNullOrEmpty(subkey) || !IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            int rc = spanky_context_menu_hkcu_subkey_exists(subkey);
            if (rc < 0) return false;
            exists = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryContextMenuIsHandlerEnabled(string clsid, out bool enabled)
    {
        enabled = true;
        if (string.IsNullOrEmpty(clsid) || !IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            int rc = spanky_context_menu_is_handler_enabled(clsid);
            if (rc < 0) return false;
            enabled = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryProbeDeviceInterruptState(
        string instanceId,
        out bool? msiSupported,
        out int? devicePolicy,
        out string maskText,
        out bool hasExplicitMask)
    {
        return TryProbeDeviceInterruptStatePhase(instanceId, out msiSupported, out devicePolicy, out maskText, out hasExplicitMask);
    }

    internal static bool TryScanPciInterruptSummary(out PciInterruptSummaryNative summary)
    {
        summary = default;
        if (!IsAvailable || Version < SystemProbesExtAbi) return false;
        try
        {
            return spanky_interrupt_scan_pci_summary(out summary) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
