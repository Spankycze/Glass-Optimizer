using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class NativeCore
{

    public static bool ChangeServiceStartTypePhase(string name, uint startType, out int error)
    {
        if (RustNativeCore.TryChangeServiceStartType(name, startType, out bool ok, out error))
        {
            return ok;
        }
        error = 0;
        nint num = OpenSCManager(null, null, 1u);
        if (num == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }
        try
        {
            nint num2 = OpenService(num, name, 2u);
            if (num2 == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }
            try
            {
                bool num3 = ChangeServiceConfig(num2, uint.MaxValue, startType, uint.MaxValue, null, null, IntPtr.Zero, null, null, null, null);
                if (!num3)
                {
                    error = Marshal.GetLastWin32Error();
                }
                return num3;
            }
            finally
            {
                CloseServiceHandle(num2);
            }
        }
        finally
        {
            CloseServiceHandle(num);
        }
    }
}

