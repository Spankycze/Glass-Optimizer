using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static class RuntimeHostNativeSessionPolicy
{
    private static readonly IntPtr Library = LoadLibrary();
    private static readonly ShouldRunDelegate? NativePolicy = LoadPolicy(Library);

    public static bool NativeExportAvailable => NativePolicy is not null;

    public static bool TryShouldRun(int sessionId, bool watchdog, bool watchdogLoop, bool hardwareBridge, out bool result)
    {
        if (NativePolicy is null)
        {
            result = false;
            return false;
        }

        result = NativePolicy(sessionId, watchdog ? 1 : 0, watchdogLoop ? 1 : 0, hardwareBridge ? 1 : 0) != 0;
        return true;
    }

    private static IntPtr LoadLibrary()
    {
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Spanky.NativeCore.dll");
        return NativeLibrary.TryLoad(path, out IntPtr library) ? library : IntPtr.Zero;
    }

    private static ShouldRunDelegate? LoadPolicy(IntPtr library)
    {
        if (library == IntPtr.Zero || !NativeLibrary.TryGetExport(library, "spanky_runtime_host_should_run_in_session", out IntPtr symbol))
            return null;

        return Marshal.GetDelegateForFunctionPointer<ShouldRunDelegate>(symbol);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ShouldRunDelegate(int sessionId, int watchdog, int watchdogLoop, int hardwareBridge);
}
