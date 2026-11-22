using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

// Shared RuntimePolicyAbi. No managed decision fallback: every denied-cache
// admission, retry, eviction and known-game lookup is decided in NativeCore.
public static partial class RustNativeCore
{
    private const int CpuDeniedMaxName = 32_768;

    // Probe outcome of the cheap PID-only first step.
    internal const int CpuDeniedSkipResolved = 0;
    internal const int CpuDeniedSkipNeedsName = 1;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_known_game(
        [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength);

    internal static bool IsKnownGameProcess(string? name)
    {
        if (name is null || name.Length > CpuDeniedMaxName) return false;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_known_game(name, (uint)name.Length) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal sealed class CpuDeniedCacheHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CpuDeniedCacheHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            // Do not gate destruction on IsAvailable: an owned Box must still
            // be released if another call has subsequently disabled admission.
            try { spanky_ai_cpu_denied_destroy(handle); return true; }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { return false; }
            catch (BadImageFormatException) { return false; }
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern CpuDeniedCacheHandle spanky_ai_cpu_denied_create();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_cpu_denied_destroy(IntPtr handle);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_denied_begin_cycle(
        CpuDeniedCacheHandle handle, long nowTicks);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_denied_probe_skip(
        CpuDeniedCacheHandle handle, int pid, int foregroundPid);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_denied_confirm_skip(CpuDeniedCacheHandle handle,
        int pid, [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_denied_record(CpuDeniedCacheHandle handle, int pid,
        [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength, int foregroundPid);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_denied_counters(CpuDeniedCacheHandle handle,
        out int suppressed, out int accessDenied, out int entries);

    internal static CpuDeniedCacheHandle? CreateAiCpuDeniedCache()
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return null;
        try
        {
            var handle = spanky_ai_cpu_denied_create();
            if (!handle.IsInvalid) return handle;
            handle.Dispose();
        }
        catch (EntryPointNotFoundException) { _available = false; }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
        return null;
    }

    private static bool CpuDeniedHandleAvailable(CpuDeniedCacheHandle? handle) =>
        handle is { IsInvalid: false, IsClosed: false } && IsAvailable && Version >= RuntimePolicyAbi;

    internal static bool TryBeginAiCpuDeniedCycle(CpuDeniedCacheHandle? handle, DateTime nowUtc)
    {
        if (!CpuDeniedHandleAvailable(handle)) return false;
        try { return spanky_ai_cpu_denied_begin_cycle(handle!, nowUtc.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryProbeAiCpuDeniedSkip(CpuDeniedCacheHandle? handle, int pid,
        int foregroundPid, out int state)
    {
        state = CpuDeniedSkipResolved;
        if (!CpuDeniedHandleAvailable(handle)) return false;
        try
        {
            int result = spanky_ai_cpu_denied_probe_skip(handle!, pid, foregroundPid);
            if (result < 0) return false;
            state = result;
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryConfirmAiCpuDeniedSkip(CpuDeniedCacheHandle? handle, int pid,
        string? name)
    {
        if (!CpuDeniedHandleAvailable(handle) || (name?.Length ?? 0) > CpuDeniedMaxName) return false;
        try
        {
            return spanky_ai_cpu_denied_confirm_skip(handle!, pid, name,
                (uint)(name?.Length ?? 0)) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryRecordAiCpuDenied(CpuDeniedCacheHandle? handle, int pid,
        string? name, int foregroundPid)
    {
        if (!CpuDeniedHandleAvailable(handle) || (name?.Length ?? 0) > CpuDeniedMaxName) return false;
        try
        {
            return spanky_ai_cpu_denied_record(handle!, pid, name,
                (uint)(name?.Length ?? 0), foregroundPid) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetAiCpuDeniedCounters(CpuDeniedCacheHandle? handle, out int suppressed,
        out int accessDenied, out int entries)
    {
        suppressed = accessDenied = entries = 0;
        if (!CpuDeniedHandleAvailable(handle)) return false;
        try
        {
            return spanky_ai_cpu_denied_counters(handle!, out suppressed, out accessDenied,
                out entries) == 1;
        }
        catch (EntryPointNotFoundException)
        {
            _available = false;
            suppressed = accessDenied = entries = 0;
            return false;
        }
        catch (DllNotFoundException)
        {
            _available = false;
            suppressed = accessDenied = entries = 0;
            return false;
        }
        catch (BadImageFormatException)
        {
            _available = false;
            suppressed = accessDenied = entries = 0;
            return false;
        }
    }
}
