using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint MemoryPurgeAbi = 0x000D8400;
    private static int _memoryPurgeAbi = -1;

    private static bool MemoryPurgeAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_memoryPurgeAbi < 0)
                _memoryPurgeAbi = Version >= MemoryPurgeAbi ? 1 : 0;
            return _memoryPurgeAbi == 1;
        }
    }

    // ABI: out_stage *mut i32 <-> out int (1..4), out_code *mut u32 <-> out uint, return i32 <-> int (1=ok, 0=failed, -1=error).
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_purge_memory_caches(out int stage, out uint code);

    internal static bool TryPurgeMemoryCaches(out bool succeeded, out int stage, out uint code)
    {
        succeeded = false;
        stage = 0;
        code = 0;
        if (!MemoryPurgeAvailable)
            return false;
        try
        {
            int verdict = spanky_purge_memory_caches(out stage, out code);
            if (verdict is not (0 or 1))
                return false;
            succeeded = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _memoryPurgeAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
