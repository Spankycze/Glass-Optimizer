using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class LianLiSlInfinityService
{

    private static string? FindControllerPathManagedPhase(Guid hidGuid, IntPtr info)
    {
        try
        {
            for (uint index = 0; ; index++)
            {
                var iface = new SpDeviceInterfaceData { cbSize = Marshal.SizeOf<SpDeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref hidGuid, index, ref iface))
                {
                    break;
                }

                SetupDiGetDeviceInterfaceDetail(info, ref iface, IntPtr.Zero, 0, out uint required, IntPtr.Zero);
                uint detailHeaderSize = (uint)(IntPtr.Size == 8 ? 8 : 6);
                if (required < detailHeaderSize || required > 65536) continue;
                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(info, ref iface, detail, required, out _, IntPtr.Zero))
                        continue;

                    string? devicePath = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (string.IsNullOrWhiteSpace(devicePath)) continue;

                    using SafeFileHandle handle = CreateFile(devicePath, 0, FileShareRead | FileShareWrite,
                        IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    if (handle.IsInvalid) continue;
                    var attr = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
                    if (!HidD_GetAttributes(handle, ref attr)) continue;
                    if (attr.VendorID != VendorId || attr.ProductID != ProductId) continue;
                    if (!TryGetCaps(handle, out HidCaps caps)) continue;
                    if (caps.FeatureReportByteLength > 0 && caps.InputReportByteLength > 0 && caps.OutputReportByteLength > 0)
                        return devicePath;
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(info); }
        return null;
    }
}
