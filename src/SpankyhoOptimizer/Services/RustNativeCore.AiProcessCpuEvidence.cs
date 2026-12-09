using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal const int AiProcessCpuEvidenceAbi = 0x000D4600;

    private static int _aiProcessCpuEvidenceAbi = -1;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_process_cpu_has_comparable_counter(
        byte readable, byte previousSeen, long previousCpuTicks, long currentCpuTicks,
        double windowSeconds, int logicalProcessors);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_process_cpu_has_representative_coverage(
        int comparableCount, int processCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_process_cpu_has_representative_foreground_coverage(
        int comparableCount, int processCount, byte foregroundComparable);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_process_cpu_try_percent(
        int instances, byte counterComparable, double consumedCpuSeconds,
        double windowSeconds, int logicalProcessors, out double percent);

    private static bool AiProcessCpuEvidenceAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            int available = _aiProcessCpuEvidenceAbi;
            if (available < 0)
            {
                available = Version >= AiProcessCpuEvidenceAbi ? 1 : 0;
                _aiProcessCpuEvidenceAbi = available;
            }
            return available == 1;
        }
    }

    internal static bool TryAiProcessCpuHasComparableCounter(
        bool readable, bool previousSeen, TimeSpan previousCpu, TimeSpan currentCpu,
        double windowSeconds, int logicalProcessors, out bool comparable)
    {
        comparable = false;
        if (!AiProcessCpuEvidenceAvailable)
            return false;
        try
        {
            comparable = spanky_ai_process_cpu_has_comparable_counter(
                (byte)(readable ? 1 : 0), (byte)(previousSeen ? 1 : 0),
                previousCpu.Ticks, currentCpu.Ticks, windowSeconds, logicalProcessors) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiProcessCpuEvidenceAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProcessCpuHasRepresentativeCoverage(
        int comparableCount, int processCount, out bool representative)
    {
        representative = false;
        if (!AiProcessCpuEvidenceAvailable)
            return false;
        try
        {
            representative = spanky_ai_process_cpu_has_representative_coverage(
                comparableCount, processCount) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiProcessCpuEvidenceAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProcessCpuHasRepresentativeForegroundCoverage(
        int comparableCount, int processCount, bool foregroundComparable,
        out bool representative)
    {
        representative = false;
        if (!AiProcessCpuEvidenceAvailable)
            return false;
        try
        {
            representative = spanky_ai_process_cpu_has_representative_foreground_coverage(
                comparableCount, processCount,
                (byte)(foregroundComparable ? 1 : 0)) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiProcessCpuEvidenceAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProcessCpuPercent(
        int instances, bool counterComparable, double consumedCpuSeconds,
        double windowSeconds, int logicalProcessors, out double? percent)
    {
        percent = null;
        if (!AiProcessCpuEvidenceAvailable)
            return false;
        try
        {
            int status = spanky_ai_process_cpu_try_percent(
                instances, (byte)(counterComparable ? 1 : 0), consumedCpuSeconds,
                windowSeconds, logicalProcessors, out double value);
            if (status == 1)
                percent = value;
            return status is 0 or 1;
        }
        catch (EntryPointNotFoundException) { _aiProcessCpuEvidenceAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
