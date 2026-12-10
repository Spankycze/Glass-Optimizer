using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class GpuNvapiUsageService
{

    private static bool EnsureReadyPhase()
    {
        try
        {
            string systemDriver = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "nvapi64.dll");
            _nativeLibrary = NativeLibrary.Load(systemDriver);
            nint export = NativeLibrary.GetExport(_nativeLibrary, "nvapi_QueryInterface");
            NvQueryInterface query = Marshal.GetDelegateForFunctionPointer<NvQueryInterface>(export);

            static T? Resolve<T>(NvQueryInterface query, uint id) where T : Delegate
            {
                nint address = query(id);
                return address == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
            }

            NvInitialize? initialize = Resolve<NvInitialize>(query, 0x0150E828);
            NvUnload? unload = Resolve<NvUnload>(query, 0xD22BDD7E);
            NvEnumPhysicalGpus? enumerate = Resolve<NvEnumPhysicalGpus>(query, 0xE5AC921F);
            _getDynamicPstates = Resolve<NvDynamicPstates>(query, 0x60DED2ED);
            _getThermalSettings = Resolve<NvThermalSettings>(query, 0xE3640A56);
            if (initialize == null || enumerate == null ||
                _getDynamicPstates == null || _getThermalSettings == null)
            {
                ResetNative();
                return false;
            }

            if (initialize() != 0)
            {
                ResetNative();
                return false;
            }
            _unload = unload;

            nint list = Marshal.AllocHGlobal(IntPtr.Size * 64);
            try
            {
                Marshal.Copy(new byte[IntPtr.Size * 64], 0, list, IntPtr.Size * 64);
                if (enumerate(list, out uint count) != 0 || count == 0 || count > 64)
                {
                    ResetNative();
                    return false;
                }

                _deviceHandle = Marshal.ReadIntPtr(list);
                if (_deviceHandle == 0)
                {
                    ResetNative();
                    return false;
                }
            }
            finally { Marshal.FreeHGlobal(list); }

            _buffer = Marshal.AllocHGlobal(BufferBytes);
            _ready = true;
            _failures = 0;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or
            EntryPointNotFoundException or BadImageFormatException or
            FileNotFoundException or UnauthorizedAccessException or
            TypeLoadException or ArgumentException or SEHException)
        {
            ResetNative();
            return false;
        }
    }
}
