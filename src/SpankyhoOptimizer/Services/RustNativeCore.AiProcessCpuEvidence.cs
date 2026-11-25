using System;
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

    internal const int ProcessCpuHistoryAbi = 0x000D5E00;
    private static int _processCpuHistoryAbi = -1;
    private static int _processCpuHistorySnapshotHint = 128 * 1024;

    internal const int AdaptiveProcessCpuHistoryAbi = 0x000D5F00;
    private static int _adaptiveProcessCpuHistoryAbi = -1;
    private static int _adaptiveProcessCpuSnapshotHint = 128 * 1024;

    internal readonly record struct ProcessCpuSnapshotRow(
        int Index, string Name, int Id, long WorkingSetBytes, ulong CpuTicks,
        int ThreadCount, bool WorkingSetReadable, bool CpuReadable, long PreviousCpuTicks);

    internal readonly record struct AdaptiveProcessCpuSnapshotRow(
        int Index, string Name, int Id, long WorkingSetBytes, ulong CpuTicks,
        int ThreadCount, bool WorkingSetReadable, bool CpuReadable, long PreviousCpuTicks,
        bool NameReused);

    internal sealed class ProcessCpuHistoryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ProcessCpuHistoryHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_process_cpu_history_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern ProcessCpuHistoryHandle spanky_process_cpu_history_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_process_cpu_history_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_process_cpu_history_snapshot_utf8(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, out ulong preparationId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_adaptive_process_cpu_snapshot_utf8(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, byte comparableWindow,
        byte refreshNames, int foregroundPid, out ulong preparationId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_process_cpu_history_reset(ProcessCpuHistoryHandle handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_process_cpu_history_commit(
        ProcessCpuHistoryHandle handle, ulong preparationId, byte[] retained,
        int retainedLength, int rowCount);

    private static bool ProcessCpuHistoryAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            int available = _processCpuHistoryAbi;
            if (available < 0)
                available = Version >= ProcessCpuHistoryAbi ? 1 : 0;
            _processCpuHistoryAbi = available;
            return available == 1;
        }
    }

    private static bool AdaptiveProcessCpuHistoryAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            int available = _adaptiveProcessCpuHistoryAbi;
            if (available < 0)
            {
                available = Version >= AdaptiveProcessCpuHistoryAbi ? 1 : 0;
                _adaptiveProcessCpuHistoryAbi = available;
            }
            return available == 1;
        }
    }

    internal static ProcessCpuHistoryHandle? CreateProcessCpuHistory()
    {
        if (!ProcessCpuHistoryAvailable)
            return null;
        try
        {
            var handle = spanky_process_cpu_history_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (EntryPointNotFoundException) { _processCpuHistoryAbi = 0; return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    internal static ProcessCpuHistoryHandle? CreateAdaptiveProcessCpuHistory()
    {
        if (!AdaptiveProcessCpuHistoryAvailable)
            return null;
        return CreateProcessCpuHistory();
    }

    internal static bool TryReadProcessCpuHistorySnapshot(
        ProcessCpuHistoryHandle handle, out IReadOnlyList<ProcessCpuSnapshotRow>? rows,
        out ulong preparationId)
    {
        rows = null;
        preparationId = 0;
        if (!ProcessCpuHistoryAvailable || handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            ulong nativePreparationId = 0;
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_process_cpu_history_snapshot_utf8(
                        handle, buffer, capacity, out nativePreparationId),
                    ref _processCpuHistorySnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return false;

            if (!TryParseProcessCpuHistoryRows(bytes, out var result))
                return false;
            if (nativePreparationId == 0)
                return false;
            preparationId = nativePreparationId;
            rows = result;
            return true;
        }
        catch (EntryPointNotFoundException) { _processCpuHistoryAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryReadAdaptiveProcessCpuSnapshot(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, out IReadOnlyList<AdaptiveProcessCpuSnapshotRow>? rows,
        out ulong preparationId)
    {
        rows = null;
        preparationId = 0;
        if (!AdaptiveProcessCpuHistoryAvailable || handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            ulong nativePreparationId = 0;
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_adaptive_process_cpu_snapshot_utf8(
                        handle, buffer, capacity, (byte)(comparableWindow ? 1 : 0),
                        (byte)(refreshNames ? 1 : 0), foregroundPid, out nativePreparationId),
                    ref _adaptiveProcessCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return false;

            if (!TryParseAdaptiveProcessCpuRows(bytes, out var result))
                return false;
            if (nativePreparationId == 0)
                return false;
            preparationId = nativePreparationId;
            rows = result;
            return true;
        }
        catch (EntryPointNotFoundException) { _adaptiveProcessCpuHistoryAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryResetProcessCpuHistory(ProcessCpuHistoryHandle handle)
    {
        if (!AdaptiveProcessCpuHistoryAvailable || handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            return spanky_process_cpu_history_reset(handle) == 1;
        }
        catch (EntryPointNotFoundException) { _adaptiveProcessCpuHistoryAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (ObjectDisposedException) { return false; }
    }

    private static bool TryParseAdaptiveProcessCpuRows(
        byte[] bytes, out List<AdaptiveProcessCpuSnapshotRow> rows)
    {
        int lineCount = 0;
        foreach (byte value in bytes)
        {
            if (value == (byte)'\n')
                lineCount++;
        }
        rows = new List<AdaptiveProcessCpuSnapshotRow>(lineCount);
        ReadOnlySpan<byte> remaining = bytes;
        while (!remaining.IsEmpty)
        {
            int newline = remaining.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = newline < 0 ? remaining : remaining[..newline];
            remaining = newline < 0 ? default : remaining[(newline + 1)..];
            if (line.IsEmpty)
                continue;
            while (line.Length > 0 && line[^1] == (byte)'\r')
                line = line[..^1];

            if (!TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> nameBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> idBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> workingSetBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> cpuTicksBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> threadCountBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> statusBytes) ||
                line.IndexOf((byte)'\t') >= 0 ||
                !Utf8Parser.TryParse(idBytes, out int id, out int consumed) || consumed != idBytes.Length ||
                !Utf8Parser.TryParse(workingSetBytes, out long workingSet, out consumed) || consumed != workingSetBytes.Length ||
                !Utf8Parser.TryParse(cpuTicksBytes, out ulong cpuTicks, out consumed) || consumed != cpuTicksBytes.Length ||
                !Utf8Parser.TryParse(threadCountBytes, out int threadCount, out consumed) || consumed != threadCountBytes.Length ||
                !Utf8Parser.TryParse(statusBytes, out uint status, out consumed) || consumed != statusBytes.Length ||
                !Utf8Parser.TryParse(line, out long previousTicks, out consumed) || consumed != line.Length)
                return false;

            string name = Encoding.UTF8.GetString(nameBytes);
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\r') || name.Contains('\n') ||
                id <= 0 || workingSet < 0 || threadCount < 0 ||
                (status & ~7u) != 0 || previousTicks < -1 ||
                (status & 4u) != 0 && previousTicks < 0)
                return false;

            rows.Add(new(rows.Count, name, id, workingSet, cpuTicks,
                threadCount, (status & 1) != 0, (status & 2) != 0, previousTicks,
                (status & 4u) != 0));
        }
        return true;
    }

    private static bool TryParseProcessCpuHistoryRows(
        byte[] bytes, out List<ProcessCpuSnapshotRow> rows)
    {
        int lineCount = 0;
        foreach (byte value in bytes)
        {
            if (value == (byte)'\n')
                lineCount++;
        }
        rows = new List<ProcessCpuSnapshotRow>(lineCount);
        ReadOnlySpan<byte> remaining = bytes;
        while (!remaining.IsEmpty)
        {
            int newline = remaining.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = newline < 0 ? remaining : remaining[..newline];
            remaining = newline < 0 ? default : remaining[(newline + 1)..];
            if (line.IsEmpty)
                continue;
            while (line.Length > 0 && line[^1] == (byte)'\r')
                line = line[..^1];

            if (!TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> nameBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> idBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> workingSetBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> cpuTicksBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> threadCountBytes) ||
                !TryTakeUtf8Field(ref line, out ReadOnlySpan<byte> statusBytes) ||
                line.IndexOf((byte)'\t') >= 0 ||
                !Utf8Parser.TryParse(idBytes, out int id, out int consumed) || consumed != idBytes.Length ||
                !Utf8Parser.TryParse(workingSetBytes, out long workingSet, out consumed) || consumed != workingSetBytes.Length ||
                !Utf8Parser.TryParse(cpuTicksBytes, out ulong cpuTicks, out consumed) || consumed != cpuTicksBytes.Length ||
                !Utf8Parser.TryParse(threadCountBytes, out int threadCount, out consumed) || consumed != threadCountBytes.Length ||
                !Utf8Parser.TryParse(statusBytes, out uint status, out consumed) || consumed != statusBytes.Length ||
                !Utf8Parser.TryParse(line, out long previousTicks, out consumed) || consumed != line.Length)
                return false;

            string name = Encoding.UTF8.GetString(nameBytes);
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\r') || name.Contains('\n') ||
                id <= 0 || workingSet < 0 || threadCount < 0 ||
                (status & ~3u) != 0 || previousTicks < -1)
                return false;

            rows.Add(new(rows.Count, name, id, workingSet, cpuTicks,
                threadCount, (status & 1) != 0, (status & 2) != 0, previousTicks));
        }
        return true;
    }

    private static bool TryTakeUtf8Field(
        ref ReadOnlySpan<byte> source, out ReadOnlySpan<byte> field)
    {
        int separator = source.IndexOf((byte)'\t');
        if (separator < 0)
        {
            field = default;
            return false;
        }
        field = source[..separator];
        source = source[(separator + 1)..];
        return true;
    }

    internal static bool TryCommitProcessCpuHistory(
        ProcessCpuHistoryHandle handle, ulong preparationId, byte[] retained, int rowCount)
    {
        if (!ProcessCpuHistoryAvailable || handle.IsInvalid || handle.IsClosed ||
            retained.Length != (rowCount + 7) / 8)
            return false;
        try
        {
            return spanky_process_cpu_history_commit(
                handle, preparationId, retained, retained.Length, rowCount) == 1;
        }
        catch (EntryPointNotFoundException) { _processCpuHistoryAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (ObjectDisposedException) { return false; }
    }
}
