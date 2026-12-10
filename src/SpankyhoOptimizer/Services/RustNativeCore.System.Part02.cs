using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_dispose_gpu_pdh();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_dispose_logical_cpu_pdh();

    internal static bool TryReadCpuSetCounts(out int count, out int groups, out int efficiencies)
    {
        count = groups = efficiencies = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_cpu_set_counts(out count, out groups, out efficiencies) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLogicalCpuPeak(out double percent, out string logicalProcessor)
    {
        percent = 0;
        logicalProcessor = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            Span<byte> buffer = stackalloc byte[64];
            nuint required = spanky_try_read_logical_cpu_peak(ref MemoryMarshal.GetReference(buffer),
                (nuint)buffer.Length, out double value);
            if (required is < 2 or > 64 || buffer[(int)required - 1] != 0 ||
                !double.IsFinite(value) || value is < 0 or > 100) return false;
            logicalProcessor = Encoding.UTF8.GetString(buffer[..((int)required - 1)]);
            percent = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLocalPrinterUsage(out int localQueues, out int pendingJobs)
    {
        localQueues = pendingJobs = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_local_printer_usage(out localQueues, out pendingJobs) != 0 &&
                localQueues >= 0 && pendingJobs >= 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadDiskPdh(out double busyPercent, out double? latencySeconds)
    {
        busyPercent = 0;
        latencySeconds = null;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_disk_pdh(out double busy, out double latency) == 0 ||
                !double.IsFinite(busy))
                return false;
            busyPercent = busy;
            if (double.IsFinite(latency) && latency >= 0)
                latencySeconds = latency;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static void DisposeDiskPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_disk_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static bool TryReadGpuPdh(out double percent)
    {
        percent = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_gpu_pdh(out percent) != 0 &&
                double.IsFinite(percent) && percent is >= 0 and <= 100;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static void DisposeGpuPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_gpu_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static void DisposeLogicalCpuPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_logical_cpu_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static bool TryCreateHighResolutionWaitableTimer(out nint timer)
    {
        timer = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_create_high_resolution_waitable_timer(out timer) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySetWaitableTimer(nint timer, ref long dueTime) =>
        IsAvailable && spanky_try_set_waitable_timer(timer, ref dueTime) != 0;

    internal static bool TryWaitWaitableTimer(nint timer, uint timeoutMs) =>
        IsAvailable && spanky_wait_waitable_timer(timer, timeoutMs) != 0;

    internal static bool TryCloseWaitableTimer(nint timer) =>
        IsAvailable && spanky_close_waitable_timer(timer) != 0;

    internal static double SampleCpu(bool warmed, ulong idle, ulong previousIdle, ulong total, ulong previousTotal)
    {
        RequireRuntimePolicy();
        return spanky_ai_sample_cpu((byte)(warmed ? 1 : 0), idle, previousIdle, total, previousTotal);
    }

    internal static double ProcessCpu(long deltaTicks, long elapsedTicks, int processors)
    {
        RequireRuntimePolicy();
        return spanky_ai_process_cpu(deltaTicks, elapsedTicks, processors);
    }

    internal static int SampleCoverage(bool warmed, bool cpuReadable, bool memoryReadable,
        bool memoryValid, bool accumulatorValid, double cpu, double total)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_coverage((byte)(warmed ? 1 : 0),
            (byte)(cpuReadable ? 1 : 0), (byte)(memoryReadable ? 1 : 0),
            (byte)(memoryValid ? 1 : 0), (byte)(accumulatorValid ? 1 : 0), cpu, total));
    }

    internal static bool SampleCpuComparable(bool previousReadable, long previousTicks, long nowTicks,
        ulong previousTotal, ulong total, ulong previousIdle, ulong idle)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_cpu_comparable((byte)(previousReadable ? 1 : 0),
            previousTicks, nowTicks, previousTotal, total, previousIdle, idle)) == 1;
    }

    internal static bool TrySampleUsedMemoryMb(ulong totalBytes, ulong availableBytes, out double usedMemoryMb)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_used_memory_mb(totalBytes, availableBytes,
            out usedMemoryMb)) == 1;
    }

    internal static void RunFixedWork()
    {
        RequireRuntimePolicy();
        if (spanky_ai_fixed_work(out _) != 1)
            throw new InvalidOperationException("NativeCore fixed-work measurement unavailable.");
    }

    internal static bool TryFanRpmAverageActive(int[]? rpms, out double average)
    {
        average = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            uint count = (uint)(rpms?.Length ?? 0);
            if (spanky_ai_fan_rpm_try_average_active(rpms, count, out average) == 1)
                return true;
            average = 0;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_curve_interpolate(
        double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback);

    internal static bool TryFanCurveInterpolate(
        double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback, out int rpm)
    {
        rpm = 0;
        if (!IsAvailable || Version < FanCurveAbi) return false;
        try
        {
            rpm = spanky_fan_curve_interpolate(
                temperature, t1, r1, t2, r2, t3, r3, t4, r4, fallback);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
