using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static class MemoryPressureService
{
    private const long SoftWorkingSetBytes = 420L * 1024 * 1024;
    private const long SystemPressureMinWorkingSetBytes = 320L * 1024 * 1024;
    // Measured on the installed 17.192.0: an untouched window settles at 215-222
    // MiB of working set with only 5.6 MiB of managed heap, so the old 256 MiB
    // floor never engaged and the trim could not run. Emptying the working set at
    // that plateau returned it to 34.4 MiB, and thirty seconds of foreground use
    // faulted back only 27 MiB, so the pages cost nothing that matters.
    private const long BackgroundTrimMinWorkingSetBytes = 192L * 1024 * 1024;
    private const long MiB = 1024L * 1024L;
    private static readonly TimeSpan BackgroundTrimInterval = TimeSpan.FromMinutes(5);
    private static DateTime _lastBackgroundTrimUtc;

    public static bool IsElevated()
    {
        try
        {
            long ws = Environment.WorkingSet;
            if (ws >= SoftWorkingSetBytes) return true;
            if (ws < SystemPressureMinWorkingSetBytes) return false;

            var info = GC.GetGCMemoryInfo();
            if (info.HighMemoryLoadThresholdBytes > 0 && info.MemoryLoadBytes > 0)
            {
                double ratio = (double)info.MemoryLoadBytes / info.HighMemoryLoadThresholdBytes;
                if (ratio >= 0.90) return true;
            }
        }
        catch { }

        return Environment.WorkingSet >= SoftWorkingSetBytes;
    }

    public static void TrimHeavyCaches(bool pressureAlreadyConfirmed = false)
    {
        if (!pressureAlreadyConfirmed && !IsElevated()) return;
        InstalledAppService.TrimHeavyCache();
        HardwareSnapshotService.TrimMemoryCache();
    }

    // A soft working-set trim only pays off while nothing is reading those pages
    // back, so it is restricted to the background and rate-limited. A trim that
    // ran during navigation would turn cached XAML pages into page faults.
    internal static bool BackgroundTrimAllowed(
        bool background,
        long workingSetBytes,
        DateTime nowUtc,
        DateTime lastTrimUtc)
    {
        if (!background) return false;
        if (workingSetBytes < BackgroundTrimMinWorkingSetBytes) return false;
        return nowUtc - lastTrimUtc >= BackgroundTrimInterval;
    }

    // Window.Activated is not raised for every minimize, so the OS state is the
    // authoritative signal here: iconic, or another window owns the foreground.
    internal static bool IsWindowBackground(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero) return false;
        if (RustNativeCore.TryIsWindowBackground(windowHandle, out bool nativeBackground))
            return nativeBackground;
        try
        {
            return IsIconic(windowHandle) || GetForegroundWindow() != windowHandle;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
    }

    // Only the resident pages are returned: committed memory, caches and Windows
    // settings stay untouched, and the pages fault back on next use.
    public static bool TryTrimBackgroundWorkingSet(IntPtr windowHandle)
    {
        long before = Environment.WorkingSet;
        DateTime now = DateTime.UtcNow;
        if (!BackgroundTrimAllowed(IsWindowBackground(windowHandle), before, now, _lastBackgroundTrimUtc))
            return false;
        if (RustNativeCore.TryTrimCurrentWorkingSet(out bool nativeSucceeded, out uint nativeWin32Error))
        {
            if (!nativeSucceeded)
            {
                LogService.Info($"WORKING_SET_BACKGROUND_TRIM_FAILED win32Error={nativeWin32Error}");
                return false;
            }
        }
        else
        {
            try
            {
                if (!K32EmptyWorkingSet(GetCurrentProcess()))
                {
                    LogService.Info($"WORKING_SET_BACKGROUND_TRIM_FAILED win32Error={Marshal.GetLastWin32Error()}");
                    return false;
                }
            }
            catch (EntryPointNotFoundException ex) { LogService.Info("WORKING_SET_BACKGROUND_TRIM_FAILED " + ex.Message); return false; }
            catch (DllNotFoundException ex) { LogService.Info("WORKING_SET_BACKGROUND_TRIM_FAILED " + ex.Message); return false; }
            catch (BadImageFormatException ex) { LogService.Info("WORKING_SET_BACKGROUND_TRIM_FAILED " + ex.Message); return false; }
        }

        _lastBackgroundTrimUtc = now;
        long after = Environment.WorkingSet;
        LogService.Info($"WORKING_SET_BACKGROUND_TRIM beforeMiB={before / (double)MiB:F1} afterMiB={after / (double)MiB:F1} freedMiB={(before - after) / (double)MiB:F1}");
        return true;
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    // kernel32 has no export named EmptyWorkingSet; that name is only the
    // Psapi.h macro, so the entry point must be the K32 symbol explicitly.
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32EmptyWorkingSet(IntPtr hProcess);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);
}
