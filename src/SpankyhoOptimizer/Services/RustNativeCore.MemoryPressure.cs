using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint MemoryPressureAbi = 0x000D8400;
    private static int _memoryPressureAbi = -1;

    private static bool MemoryPressureAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_memoryPressureAbi < 0)
                _memoryPressureAbi = Version >= MemoryPressureAbi ? 1 : 0;
            return _memoryPressureAbi == 1;
        }
    }

    // ABI: hwnd isize (pointer-sized) <-> IntPtr, return i32 <-> int (1=background, 0=foreground, -1=error).
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_is_window_background(IntPtr hwnd);

    // ABI: out_win32_error *mut u32 <-> out uint, return i32 <-> int (1=ok, 0=failed, -1=error).
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_trim_current_working_set(out uint win32Error);

    internal static bool TryIsWindowBackground(IntPtr hwnd, out bool background)
    {
        background = false;
        if (!MemoryPressureAvailable)
            return false;
        try
        {
            int verdict = spanky_is_window_background(hwnd);
            if (verdict is not (0 or 1))
                return false;
            background = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _memoryPressureAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryTrimCurrentWorkingSet(out bool succeeded, out uint win32Error)
    {
        succeeded = false;
        win32Error = 0;
        if (!MemoryPressureAvailable)
            return false;
        try
        {
            int verdict = spanky_trim_current_working_set(out win32Error);
            if (verdict is not (0 or 1))
                return false;
            succeeded = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _memoryPressureAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
