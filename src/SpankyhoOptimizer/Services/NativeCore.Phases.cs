using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class NativeCore
{

    public static IReadOnlyList<DeviceInfo> GetPresentDevicesPhase(List<DeviceInfo> list, nint num)
    {
        try
        {
            uint num2 = 0u;
            while (true)
            {
                SP_DEVINFO_DATA data = new SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>()
                };
                if (!SetupDiEnumDeviceInfo(num, num2, ref data))
                {
                    break;
                }
                StringBuilder stringBuilder = new StringBuilder(1024);
                if (SetupDiGetDeviceInstanceId(num, ref data, stringBuilder, (uint)stringBuilder.Capacity, out var _))
                {
                    string text = Prop(num, ref data, 12u);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        text = Prop(num, ref data, 0u);
                    }
                    string manufacturer = Prop(num, ref data, SPDRP_MFG);
                    int problemCode = 0;
                    if (CM_Get_DevNode_Status(out _, out uint problem, data.DevInst, 0) == 0)
                        problemCode = unchecked((int)problem);
                    list.Add(new DeviceInfo(
                        stringBuilder.ToString(),
                        Prop(num, ref data, SPDRP_CLASS),
                        text,
                        Present: true,
                        string.IsNullOrWhiteSpace(manufacturer) ? "Unknown" : manufacturer,
                        problemCode));
                }
                num2++;
            }
            return list;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(num);
        }
    }
}
