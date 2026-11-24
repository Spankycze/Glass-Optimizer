using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AdaptiveProcessSampleMetricWindowAbi = 0x000D4900;

    internal enum AdaptiveProcessSampleMetricAddResult
    {
        Failed = -1,
        Rejected = 0,
        Added = 1
    }

    internal sealed class AdaptiveProcessSampleMetricWindowHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public AdaptiveProcessSampleMetricWindowHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_adaptive_process_sample_metric_window_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdaptiveProcessSampleMetricSnapshot
    {
        internal int Scans;
        internal double MeanMs;
        internal double MinMs;
        internal double MaxMs;
        internal double MeanAllocatedB;
        internal long MaxAllocatedB;
        internal double MeanProcesses;
        internal int MaxProcesses;
        internal double MeanThreads;
        internal int MaxThreads;
        internal long NativeNameReads;
        internal long ReusedNames;
        internal long NativeWorkingSetReads;
        internal long WorkingSetCacheHits;
        internal int WorkingSetRefreshes;
        internal long DuplicateCandidatesSkipped;
        internal long NativeCpuReadAttempts;
        internal long CpuAccessDenied;
        internal long SuppressedDeniedCpuReads;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern AdaptiveProcessSampleMetricWindowHandle
        spanky_adaptive_process_sample_metric_window_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_adaptive_process_sample_metric_window_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_process_sample_metric_window_add(
        AdaptiveProcessSampleMetricWindowHandle handle,
        double wallMs, long allocatedB, int processCount, int threadCount,
        int nativeNameReads, int reusedNames,
        int nativeWorkingSetReads, int cacheHits, byte refreshed,
        int duplicateCandidatesSkipped,
        int nativeCpuReadAttempts, int cpuAccessDenied,
        int suppressedDeniedCpuReads);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_process_sample_metric_window_read(
        AdaptiveProcessSampleMetricWindowHandle handle,
        out AdaptiveProcessSampleMetricSnapshot snapshot);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_adaptive_process_sample_metric_window_take_and_reset(
        AdaptiveProcessSampleMetricWindowHandle handle,
        out AdaptiveProcessSampleMetricSnapshot snapshot);

    internal static AdaptiveProcessSampleMetricWindowHandle? CreateAdaptiveProcessSampleMetricWindow()
    {
        if (!IsAvailable || Version < AdaptiveProcessSampleMetricWindowAbi)
            return null;
        try
        {
            var handle = spanky_adaptive_process_sample_metric_window_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return null;
        }
    }

    internal static AdaptiveProcessSampleMetricAddResult AddAdaptiveProcessSampleMetric(
        AdaptiveProcessSampleMetricWindowHandle handle,
        double wallMs, long allocatedB, int processCount, int threadCount,
        int nativeNameReads, int reusedNames,
        int nativeWorkingSetReads, int cacheHits, bool refreshed,
        int duplicateCandidatesSkipped = 0,
        int nativeCpuReadAttempts = 0, int cpuAccessDenied = 0,
        int suppressedDeniedCpuReads = 0)
    {
        if (handle.IsInvalid || handle.IsClosed)
            return AdaptiveProcessSampleMetricAddResult.Failed;
        if (!double.IsFinite(wallMs) || wallMs < 0 || allocatedB < 0 ||
            processCount < 0 || threadCount < 0 ||
            nativeNameReads < 0 || reusedNames < 0 ||
            nativeWorkingSetReads < 0 || cacheHits < 0 ||
            duplicateCandidatesSkipped < 0 ||
            nativeCpuReadAttempts < 0 || cpuAccessDenied < 0 ||
            suppressedDeniedCpuReads < 0)
            return AdaptiveProcessSampleMetricAddResult.Rejected;
        try
        {
            int status = spanky_adaptive_process_sample_metric_window_add(
                handle, wallMs, allocatedB, processCount, threadCount,
                nativeNameReads, reusedNames,
                nativeWorkingSetReads, cacheHits, (byte)(refreshed ? 1 : 0),
                duplicateCandidatesSkipped,
                nativeCpuReadAttempts, cpuAccessDenied,
                suppressedDeniedCpuReads);
            return status switch
            {
                1 => AdaptiveProcessSampleMetricAddResult.Added,
                0 => AdaptiveProcessSampleMetricAddResult.Rejected,
                _ => AdaptiveProcessSampleMetricAddResult.Failed
            };
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return AdaptiveProcessSampleMetricAddResult.Failed;
        }
        catch (ObjectDisposedException)
        {
            return AdaptiveProcessSampleMetricAddResult.Failed;
        }
    }

    internal static bool TryReadAdaptiveProcessSampleMetric(
        AdaptiveProcessSampleMetricWindowHandle handle,
        out AdaptiveProcessSampleMetricWindow.Snapshot snapshot)
    {
        snapshot = default;
        if (handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            if (spanky_adaptive_process_sample_metric_window_read(handle, out var value) != 1 ||
                !ValidAdaptiveProcessSampleMetricSnapshot(value))
                return false;
            snapshot = ToAdaptiveProcessSampleMetricSnapshot(value);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    internal static bool TryTakeAndResetAdaptiveProcessSampleMetric(
        AdaptiveProcessSampleMetricWindowHandle handle,
        out AdaptiveProcessSampleMetricWindow.Snapshot snapshot)
    {
        snapshot = default;
        if (handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            if (spanky_adaptive_process_sample_metric_window_take_and_reset(handle, out var value) != 1 ||
                !ValidAdaptiveProcessSampleMetricSnapshot(value))
                return false;
            snapshot = ToAdaptiveProcessSampleMetricSnapshot(value);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private static bool ValidAdaptiveProcessSampleMetricSnapshot(
        AdaptiveProcessSampleMetricSnapshot value) =>
        value.MaxProcesses >= 0 && value.MaxThreads >= 0 &&
        value.MaxAllocatedB >= 0 &&
        (value.Scans != 0 ||
            (value.MeanMs == 0 && value.MinMs == 0 && value.MaxMs == 0 &&
             value.MeanAllocatedB == 0 && value.MeanProcesses == 0 && value.MeanThreads == 0 &&
             value.NativeNameReads == 0 && value.ReusedNames == 0 &&
             value.NativeWorkingSetReads == 0 && value.WorkingSetCacheHits == 0 &&
             value.DuplicateCandidatesSkipped == 0 && value.NativeCpuReadAttempts == 0 &&
             value.CpuAccessDenied == 0 && value.SuppressedDeniedCpuReads == 0));

    private static AdaptiveProcessSampleMetricWindow.Snapshot ToAdaptiveProcessSampleMetricSnapshot(
        AdaptiveProcessSampleMetricSnapshot value) => new(
        value.Scans, value.MeanMs, value.MinMs, value.MaxMs,
        value.MeanAllocatedB, value.MaxAllocatedB,
        value.MeanProcesses, value.MaxProcesses, value.MeanThreads, value.MaxThreads,
        value.NativeNameReads, value.ReusedNames,
        value.NativeWorkingSetReads, value.WorkingSetCacheHits,
        value.WorkingSetRefreshes, value.DuplicateCandidatesSkipped,
        value.NativeCpuReadAttempts, value.CpuAccessDenied,
        value.SuppressedDeniedCpuReads);
}
