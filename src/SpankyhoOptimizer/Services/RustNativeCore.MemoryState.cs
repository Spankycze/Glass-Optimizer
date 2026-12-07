using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint MemoryStateAbi = 0x000D8A00;

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryManagementSnapshotNative
    {
        public ulong TotalPhysBytes;
        public ulong AvailPhysBytes;
        public int LargeSystemCache;
        public int DisablePagingExecutive;
        public int Win32PrioritySeparation;
        public int AutomaticManagedPagefile;
        public byte HasLargeSystemCache;
        public byte HasDisablePagingExecutive;
        public byte HasWin32PrioritySeparation;
        public byte HasAutomaticManagedPagefile;
        public uint Reserved;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_memory_state_read_snapshot(
        out MemoryManagementSnapshotNative snapshot,
        [Out] byte[]? pagingFilesUtf8,
        nuint pagingFilesCapacity,
        out nuint pagingFilesLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_memory_state_set_large_system_cache(
        int value,
        out int readback,
        out int error);

    internal static bool TryReadMemoryManagementSnapshot(
        out int largeSystemCache,
        out int disablePagingExecutive,
        out int prioritySeparation,
        out bool? automaticPagefile,
        out ulong totalBytes,
        out ulong availableBytes,
        out string pagingFilesRegistry)
    {
        largeSystemCache = 0;
        disablePagingExecutive = 0;
        prioritySeparation = 0;
        automaticPagefile = null;
        totalBytes = 0;
        availableBytes = 0;
        pagingFilesRegistry = string.Empty;

        if (!IsAvailable || Version < MemoryStateAbi) return false;
        try
        {
            byte[] buffer = new byte[1024];
            int rc = spanky_memory_state_read_snapshot(
                out var snap,
                buffer,
                (nuint)buffer.Length,
                out nuint len);
            if (rc != 1 ||
                snap.TotalPhysBytes == 0 ||
                snap.AvailPhysBytes > snap.TotalPhysBytes ||
                snap.HasLargeSystemCache == 0 ||
                snap.HasWin32PrioritySeparation == 0 ||
                (snap.HasAutomaticManagedPagefile != 0 && snap.AutomaticManagedPagefile is not (0 or 1)))
            {
                return false;
            }

            if (len > (nuint)buffer.Length && len <= 65536)
            {
                buffer = new byte[(int)len];
                rc = spanky_memory_state_read_snapshot(
                    out snap,
                    buffer,
                    (nuint)buffer.Length,
                    out len);
                if (rc != 1) return false;
            }

            largeSystemCache = snap.LargeSystemCache;
            disablePagingExecutive = snap.HasDisablePagingExecutive != 0 ? snap.DisablePagingExecutive : 0;
            prioritySeparation = snap.Win32PrioritySeparation;
            if (snap.HasAutomaticManagedPagefile != 0)
                automaticPagefile = snap.AutomaticManagedPagefile != 0;
            totalBytes = snap.TotalPhysBytes;
            availableBytes = snap.AvailPhysBytes;
            if (len > 0)
            {
                int copyLen = (int)Math.Min((ulong)len, (ulong)buffer.Length);
                pagingFilesRegistry = Encoding.UTF8.GetString(buffer, 0, copyLen);
            }
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySetLargeSystemCache(int value, out int outcome, out int readback, out int error)
    {
        outcome = -1;
        readback = -1;
        error = 0;
        if (value < 0 || !IsAvailable || Version < MemoryStateAbi) return false;
        try
        {
            int rc = spanky_memory_state_set_large_system_cache(value, out readback, out error);
            if (rc < 0) return false;
            outcome = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
