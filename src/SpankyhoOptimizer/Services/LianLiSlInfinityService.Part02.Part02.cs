using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class LianLiSlInfinityService
{
    private static int[] ReadFanRpmsCore(SafeFileHandle handle)
    {
        return ReadFanRpmsCorePhase(handle);
    }

    private static void ThrowIfNativeHidFailed(int stage, uint detailA, uint detailB)
    {
        if (stage >= 2)
            throw new InvalidOperationException(
                "Lian Li controller nereaguje ani po automatickém reconnectu.",
                CreateNativeHidFailure(stage, detailA, detailB));
    }

    private static Exception CreateNativeHidFailure(int stage, uint detailA, uint detailB) => stage switch
    {
        2 => new InvalidOperationException("Lian Li SL-Infinity controller 0CF2:A102 nebyl nalezen."),
        3 => new Win32Exception(unchecked((int)detailA), "Nelze otevřít Lian Li HID controller."),
        4 => new InvalidOperationException("Lian Li HID rozhraní nemá Input Report."),
        5 => new InvalidOperationException("Lian Li HID rozhraní nemá Output Report."),
        6 => new InvalidOperationException("Lian Li HID rozhraní nemá Feature Report."),
        7 => new InvalidOperationException($"Lian Li Output Report je moc dlouhý ({detailA}>{detailB})."),
        8 => new Win32Exception(
            unchecked((int)detailA),
            $"Lian Li Output Report selhal ({detailB >> 16}/{detailB & 0xFFFF}, win32={unchecked((int)detailA)})."),
        9 => new Win32Exception(unchecked((int)detailA), $"Lian Li Feature Report selhal ({detailB} B)."),
        10 => new Win32Exception(unchecked((int)detailA), "Lian Li RPM Input Report selhal."),
        11 => new InvalidOperationException($"Lian Li RPM report je krátký ({detailA} B)."),
        _ => new InvalidOperationException(
            $"Lian Li RPM report obsahuje neplatnou hodnotu {detailA} na kanálu {detailB}."),
    };

    // Rebuilds, from the native stage code, the exact exception the managed
    // transaction would have thrown for the same driver refusal.
    private static Exception CreateFanReadFailure(int stage, uint detailA, uint detailB) => stage switch
    {
        2 => new InvalidOperationException("Lian Li HID rozhraní nemá Input Report."),
        3 => new InvalidOperationException("Lian Li HID rozhraní nemá Feature Report."),
        4 => new Win32Exception(unchecked((int)detailA), $"Lian Li Feature Report selhal ({detailB} B)."),
        5 => new Win32Exception(unchecked((int)detailA), "Lian Li RPM Input Report selhal."),
        6 => new InvalidOperationException($"Lian Li RPM report je krátký ({detailA} B)."),
        _ => new InvalidOperationException(
            $"Lian Li RPM report obsahuje neplatnou hodnotu {detailA} na kanálu {detailB}."),
    };

    private static bool TryGetCaps(SafeFileHandle handle, out HidCaps caps)
    {
        caps = default;
        if (!HidD_GetPreparsedData(handle, out IntPtr preparsed) || preparsed == IntPtr.Zero)
            return false;
        try
        {
            return HidP_GetCaps(preparsed, out caps) >= 0;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    // Interface enumeration is a pure read, so a trusted native answer is
    // final: an empty one means the scan saw no matching controller and only
    // an untrusted one falls back to the managed enumeration below.
    private static string? FindControllerPath()
    {
        string? native = RustNativeCore.TryFindHidControllerPath(VendorId, ProductId);
        if (native != null) return native.Length == 0 ? null : native;
        return FindControllerPathManaged();
    }

    private static string? FindControllerPathManaged()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr info = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        // SetupDiGetClassDevs is documented to fail with either INVALID_HANDLE_VALUE
        // or NULL, and a NULL device-info set must never reach the enumerator.
        if (info == InvalidHandleValue || info == IntPtr.Zero) return null;

        return FindControllerPathManagedPhase(hidGuid, info);
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HidAttributes attributes);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetInputReport(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidCaps capabilities);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int bytesToWrite,
        out int bytesWritten, IntPtr overlapped);
}
