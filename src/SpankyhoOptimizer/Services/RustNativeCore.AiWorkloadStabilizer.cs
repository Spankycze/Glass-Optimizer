using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiWorkloadStabilizerAbi = 0x000D4C00;
    private static int _aiWorkloadStabilizerAbi = -1;

    private static bool AiWorkloadStabilizerAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiWorkloadStabilizerAbi < 0)
                _aiWorkloadStabilizerAbi = Version >= AiWorkloadStabilizerAbi ? 1 : 0;
            return _aiWorkloadStabilizerAbi == 1;
        }
    }

    internal sealed class AiWorkloadStabilizerHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public AiWorkloadStabilizerHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_ai_workload_stabilizer_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AiWorkloadStabilizerSnapshot
    {
        internal int Stable;
        internal int Candidate;
        internal int Votes;
        internal long LastObservedCpuSampleTicks;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern AiWorkloadStabilizerHandle spanky_ai_workload_stabilizer_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_workload_stabilizer_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_stabilizer_update(
        AiWorkloadStabilizerHandle handle, int observed,
        out AiWorkloadStabilizerSnapshot snapshot);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_stabilizer_update_distinct(
        AiWorkloadStabilizerHandle handle, int observed, long cpuSampleTicks,
        out AiWorkloadStabilizerSnapshot snapshot);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_stabilizer_reset(
        AiWorkloadStabilizerHandle handle);

    internal static AiWorkloadStabilizerHandle? CreateAiWorkloadStabilizer()
    {
        if (!AiWorkloadStabilizerAvailable)
            return null;
        try
        {
            var handle = spanky_ai_workload_stabilizer_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (EntryPointNotFoundException) { _aiWorkloadStabilizerAbi = 0; return null; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return null; }
    }

    internal static bool TryUpdateAiWorkloadStabilizer(
        AiWorkloadStabilizerHandle handle, AiWorkloadClass observed,
        out AiWorkloadStabilizerSnapshot snapshot)
    {
        snapshot = default;
        if (handle.IsInvalid || handle.IsClosed || observed is < AiWorkloadClass.Unknown or > AiWorkloadClass.Game)
            return false;
        try
        {
            if (spanky_ai_workload_stabilizer_update(handle, (int)observed, out var value) != 1 ||
                !ValidAiWorkloadStabilizerSnapshot(value))
                return false;
            snapshot = value;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiWorkloadStabilizerAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
        catch (ObjectDisposedException)
        { return false; }
    }

    internal static bool TryUpdateDistinctAiWorkloadStabilizer(
        AiWorkloadStabilizerHandle handle, AiWorkloadClass observed, DateTime cpuSampleUtc,
        out AiWorkloadStabilizerSnapshot snapshot)
    {
        snapshot = default;
        if (handle.IsInvalid || handle.IsClosed || cpuSampleUtc.Ticks < 0 ||
            observed is < AiWorkloadClass.Unknown or > AiWorkloadClass.Game)
            return false;
        try
        {
            if (spanky_ai_workload_stabilizer_update_distinct(
                    handle, (int)observed, cpuSampleUtc.Ticks, out var value) != 1 ||
                !ValidAiWorkloadStabilizerSnapshot(value))
                return false;
            snapshot = value;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiWorkloadStabilizerAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
        catch (ObjectDisposedException)
        { return false; }
    }

    internal static bool TryResetAiWorkloadStabilizer(AiWorkloadStabilizerHandle handle)
    {
        if (handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            return spanky_ai_workload_stabilizer_reset(handle) == 1;
        }
        catch (EntryPointNotFoundException) { _aiWorkloadStabilizerAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
        catch (ObjectDisposedException)
        { return false; }
    }

    private static bool ValidAiWorkloadStabilizerSnapshot(AiWorkloadStabilizerSnapshot value) =>
        value.Stable is >= (int)AiWorkloadClass.Unknown and <= (int)AiWorkloadClass.Game &&
        value.Candidate is >= (int)AiWorkloadClass.Unknown and <= (int)AiWorkloadClass.Game &&
        value.Votes is >= 0 and <= 2 &&
        value.LastObservedCpuSampleTicks >= 0;
}
