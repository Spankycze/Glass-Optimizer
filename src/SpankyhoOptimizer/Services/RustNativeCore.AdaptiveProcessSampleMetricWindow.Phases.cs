using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static AdaptiveProcessSampleMetricAddResult AddAdaptiveProcessSampleMetricPhase(AdaptiveProcessSampleMetricWindowHandle handle, double wallMs, long allocatedB, int processCount, int threadCount, int nativeNameReads, int reusedNames, int nativeWorkingSetReads, int cacheHits, bool refreshed, int duplicateCandidatesSkipped, int nativeCpuReadAttempts, int cpuAccessDenied, int suppressedDeniedCpuReads)
    {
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
}
