using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint SysSecurityAbi = 0x000D8900;

    internal const int WorkerIpcPathValid = 0;
    internal const int WorkerIpcPathInvalidShape = 1;
    internal const int WorkerIpcPathRootReparsePoint = 2;
    internal const int WorkerIpcPathAlreadyExists = 3;

    internal const int UsbPowerDisableOk = 0;
    internal const int UsbPowerDisableAccessDenied = 1;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_ipc_check_safe_root(
        [MarshalAs(UnmanagedType.LPWStr)] string rootPath);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_ipc_validate_output_path(
        [MarshalAs(UnmanagedType.LPWStr)] string rootPath,
        [MarshalAs(UnmanagedType.LPWStr)] string candidatePath,
        [Out] char[]? outFull,
        uint outCapacity,
        out uint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_usb_power_disable_device_power_saving(
        out uint changed,
        out uint failed,
        out int error);

    internal static bool TryCheckWorkerIpcSafeRoot(string rootPath, out bool isReparsePoint)
    {
        isReparsePoint = false;
        if (string.IsNullOrWhiteSpace(rootPath) || !IsAvailable || Version < SysSecurityAbi)
            return false;
        try
        {
            int rc = spanky_worker_ipc_check_safe_root(rootPath);
            if (rc < 0) return false;
            isReparsePoint = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryValidateWorkerIpcOutputPath(
        string rootPath,
        string candidatePath,
        out int status,
        out string fullPath)
    {
        status = -1;
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rootPath) ||
            string.IsNullOrWhiteSpace(candidatePath) ||
            !IsAvailable ||
            Version < SysSecurityAbi)
        {
            return false;
        }

        try
        {
            char[] buffer = new char[4096];
            int rc = spanky_worker_ipc_validate_output_path(
                rootPath,
                candidatePath,
                buffer,
                (uint)buffer.Length,
                out uint outLen);
            if (rc < 0) return false;
            status = rc;
            if (rc == WorkerIpcPathValid)
            {
                if (outLen == 0 || outLen >= (uint)buffer.Length)
                    return false;
                fullPath = new string(buffer, 0, (int)outLen);
            }
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryDisableUsbDevicePowerSaving(
        out int status,
        out int changed,
        out int failed,
        out int error)
    {
        status = -1;
        changed = 0;
        failed = 0;
        error = 0;
        if (!IsAvailable || Version < SysSecurityAbi)
            return false;

        try
        {
            int rc = spanky_usb_power_disable_device_power_saving(
                out uint rawChanged,
                out uint rawFailed,
                out error);
            if (rc < 0) return false;
            status = rc;
            changed = rawChanged > int.MaxValue ? int.MaxValue : (int)rawChanged;
            failed = rawFailed > int.MaxValue ? int.MaxValue : (int)rawFailed;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
