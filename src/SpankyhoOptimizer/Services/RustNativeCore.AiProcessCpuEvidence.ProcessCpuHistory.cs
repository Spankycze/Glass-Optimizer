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

    internal readonly record struct AdaptiveProcessLoadTarget(
        int Instances, int ProcessId, bool CpuComparable, double? CpuPercent,
        long WorkingSetBytes, bool WorkingSetReadable);

    internal readonly record struct AdaptiveProcessLoadSummary(
        int ProcessCount, int ProcessThreadCount, int ComparableCpuCounters,
        int InvalidCpuCounterDeltas, int ReusedProcessNames, int NativeProcessNames,
        bool ForegroundFound, bool ForegroundCpuComparable, string ForegroundProcess,
        bool GameActive, double TotalPercent, string TopProcess, double TopPercent,
        int DuplicateWorkingSetCandidates, bool HasRepresentativeCpuCoverage,
        byte[] RetainedMask, AdaptiveProcessLoadTarget[] Targets)
    {
        internal AdaptiveProcessLoadTarget OneDrive => Targets[0];
        internal AdaptiveProcessLoadTarget Dropbox => Targets[1];
        internal AdaptiveProcessLoadTarget EpicGamesLauncher => Targets[2];
        internal AdaptiveProcessLoadTarget QBittorrent => Targets[3];
        internal AdaptiveProcessLoadTarget SearchIndexer => Targets[4];
        internal AdaptiveProcessLoadTarget SearchProtocolHost => Targets[5];
        internal AdaptiveProcessLoadTarget SearchFilterHost => Targets[6];
    }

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
