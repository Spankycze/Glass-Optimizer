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

    internal const int AdaptiveProcessLoadAbi = 0x000D6600;

    private static int _adaptiveProcessLoadAbi = -1;

    private static int _adaptiveProcessLoadSummaryHint = 16 * 1024;

    [ThreadStatic] private static byte[]? _adaptiveProcessLoadSummaryBuffer;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_adaptive_process_cpu_snapshot_utf8(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, byte comparableWindow,
        byte refreshNames, int foregroundPid, out ulong preparationId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_adaptive_process_load_summary_binary(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, byte comparableWindow,
        byte refreshNames, int foregroundPid, double elapsedSeconds, int logicalProcessors,
        out ulong preparationId);

    private static bool AdaptiveProcessLoadAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            int available = _adaptiveProcessLoadAbi;
            if (available < 0)
                available = Version >= AdaptiveProcessLoadAbi ? 1 : 0;
            _adaptiveProcessLoadAbi = available;
            return available == 1;
        }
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

    internal static bool TryReadAdaptiveProcessLoadSummary(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, double elapsedSeconds, int logicalProcessors,
        out AdaptiveProcessLoadSummary summary, out ulong preparationId) =>
        TryReadAdaptiveProcessLoadSummary(
            handle, comparableWindow, refreshNames, foregroundPid, elapsedSeconds,
            logicalProcessors, null, null, out summary, out preparationId);

    internal static bool TryReadAdaptiveProcessLoadSummary(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, double elapsedSeconds, int logicalProcessors,
        byte[]? retainedBuffer, AdaptiveProcessLoadTarget[]? targetBuffer,
        out AdaptiveProcessLoadSummary summary, out ulong preparationId)
    {
        summary = default!;
        preparationId = 0;
        if (!AdaptiveProcessLoadAvailable || handle.IsInvalid || handle.IsClosed ||
            foregroundPid < 0 || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0 ||
            logicalProcessors <= 0)
            return false;

        const int maxSummaryBytes = 1024 * 1024;
        try
        {
            ulong nativePreparationId = 0;
            int summaryLength = 0;
            int summaryCapacity = _adaptiveProcessLoadSummaryHint;
            byte[] summaryBuffer = _adaptiveProcessLoadSummaryBuffer ?? Array.Empty<byte>();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (summaryCapacity <= 0 || summaryCapacity > maxSummaryBytes)
                    return false;
                if (summaryBuffer.Length < summaryCapacity)
                {
                    summaryBuffer = new byte[summaryCapacity];
                    _adaptiveProcessLoadSummaryBuffer = summaryBuffer;
                }
                GCHandle bufferHandle = GCHandle.Alloc(summaryBuffer, GCHandleType.Pinned);
                nint written;
                try
                {
                    written = spanky_get_adaptive_process_load_summary_binary(
                        handle, bufferHandle.AddrOfPinnedObject(), (nuint)summaryCapacity,
                        (byte)(comparableWindow ? 1 : 0), (byte)(refreshNames ? 1 : 0),
                        foregroundPid, elapsedSeconds, logicalProcessors, out nativePreparationId);
                }
                finally
                {
                    bufferHandle.Free();
                }
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxSummaryBytes)
                        return false;
                    if (needed > _adaptiveProcessLoadSummaryHint)
                        _adaptiveProcessLoadSummaryHint = (int)needed;
                    summaryCapacity = (int)needed;
                    continue;
                }
                if (written <= 0 || written > summaryCapacity)
                    return false;
                summaryLength = (int)written;
                break;
            }
            if (summaryLength <= 0 || nativePreparationId == 0)
                return false;

            if (!TryParseAdaptiveProcessLoadSummary(
                    summaryBuffer.AsSpan(0, summaryLength), retainedBuffer, targetBuffer, out var parsed))
                return false;
            summary = parsed;
            preparationId = nativePreparationId;
            return true;
        }
        catch (EntryPointNotFoundException) { _adaptiveProcessLoadAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (ObjectDisposedException) { return false; }
        catch (OverflowException) { return false; }
    }

    private const uint AdaptiveProcessLoadMagic = 0x324C5041;

    private static readonly UTF8Encoding StrictSummaryUtf8 = new(false, true);

    internal static bool TryParseAdaptiveProcessLoadSummary(
        ReadOnlySpan<byte> bytes, out AdaptiveProcessLoadSummary summary) =>
        TryParseAdaptiveProcessLoadSummary(bytes, null, null, out summary);

    internal static bool TryParseAdaptiveProcessLoadSummary(
        ReadOnlySpan<byte> bytes, byte[]? retainedBuffer,
        AdaptiveProcessLoadTarget[]? targetBuffer, out AdaptiveProcessLoadSummary summary)
    {
        summary = default!;
        if (!TryReadSummaryU32(ref bytes, out uint magic) || magic != AdaptiveProcessLoadMagic ||
            !TryReadSummaryU32(ref bytes, out uint flags) || (flags & ~0xFu) != 0 ||
            !TryReadSummaryI32(ref bytes, out int processCount) ||
            !TryReadSummaryI32(ref bytes, out int threadCount) ||
            !TryReadSummaryI32(ref bytes, out int comparableCount) ||
            !TryReadSummaryI32(ref bytes, out int invalidDeltas) ||
            !TryReadSummaryI32(ref bytes, out int reusedNames) ||
            !TryReadSummaryI32(ref bytes, out int nativeNames) ||
            !TryReadSummaryF64(ref bytes, out double totalPercent) ||
            !TryReadSummaryString(ref bytes, out string foregroundProcess) ||
            !TryReadSummaryString(ref bytes, out string topProcess) ||
            !TryReadSummaryF64(ref bytes, out double topPercent) ||
            !TryReadSummaryI32(ref bytes, out int duplicateCandidates) ||
            processCount is < 0 or > 16 * 1024 * 1024 || threadCount < 0 ||
            comparableCount < 0 || invalidDeltas < 0 || reusedNames < 0 || nativeNames < 0 ||
            duplicateCandidates < 0 || comparableCount > processCount || invalidDeltas > processCount ||
            reusedNames > processCount || nativeNames != processCount - reusedNames ||
            !double.IsFinite(totalPercent) || totalPercent is < 0 or > 100 ||
            !double.IsFinite(topPercent) || topPercent is < 0 or > 100)
            return false;

        int retainedLength = processCount / 8 + (processCount % 8 == 0 ? 0 : 1);
        if (!TryReadSummaryU32(ref bytes, out uint encodedRetainedLength) ||
            encodedRetainedLength != (uint)retainedLength || bytes.Length < retainedLength)
            return false;
        if (retainedBuffer is null || retainedBuffer.Length != retainedLength)
        {
            retainedBuffer = new byte[retainedLength];
        }
        bytes[..retainedLength].CopyTo(retainedBuffer);
        bytes = bytes[retainedLength..];

        if (targetBuffer is null || targetBuffer.Length != 7)
        {
            targetBuffer = new AdaptiveProcessLoadTarget[7];
        }
        var targets = targetBuffer;
        for (int index = 0; index < targets.Length; index++)
        {
            if (!TryReadSummaryI32(ref bytes, out int instances) ||
                !TryReadSummaryI32(ref bytes, out int pid) ||
                !TryReadSummaryU32(ref bytes, out uint targetFlags) ||
                (targetFlags & ~0x7u) != 0 ||
                !TryReadSummaryI64(ref bytes, out long workingSet) ||
                !TryReadSummaryF64(ref bytes, out double cpuPercentValue) ||
                instances < 0 || instances > processCount || workingSet < 0 ||
                instances == 1 && pid <= 0 || instances != 1 && pid != 0)
                return false;

            bool comparable = (targetFlags & 0x1u) != 0;
            bool workingSetReadable = (targetFlags & 0x2u) != 0;
            bool cpuPresent = (targetFlags & 0x4u) != 0;
            double? cpuPercent = null;
            if (cpuPresent)
            {
                if (instances != 1 || !comparable || !double.IsFinite(cpuPercentValue) ||
                    cpuPercentValue is < 0 or > 100)
                    return false;
                cpuPercent = cpuPercentValue;
            }
            else if (instances == 1 && comparable)
            {
                return false;
            }
            targets[index] = new(instances, instances == 1 ? pid : 0,
                comparable, cpuPercent, workingSet, workingSetReadable);
        }

        if (!bytes.IsEmpty)
            return false;
        summary = new(processCount, threadCount, comparableCount, invalidDeltas,
            reusedNames, nativeNames, (flags & 0x1u) != 0, (flags & 0x2u) != 0,
            foregroundProcess, (flags & 0x4u) != 0, totalPercent, topProcess,
            topPercent, duplicateCandidates, (flags & 0x8u) != 0, retainedBuffer, targets);
        return true;
    }

    private static bool TryReadSummaryU32(ref ReadOnlySpan<byte> source, out uint value)
    {
        if (source.Length < 4)
        {
            value = 0;
            return false;
        }
        value = BinaryPrimitives.ReadUInt32LittleEndian(source);
        source = source[4..];
        return true;
    }

    private static bool TryReadSummaryI32(ref ReadOnlySpan<byte> source, out int value)
    {
        if (source.Length < 4)
        {
            value = 0;
            return false;
        }
        value = BinaryPrimitives.ReadInt32LittleEndian(source);
        source = source[4..];
        return true;
    }

    private static bool TryReadSummaryI64(ref ReadOnlySpan<byte> source, out long value)
    {
        if (source.Length < 8)
        {
            value = 0;
            return false;
        }
        value = BinaryPrimitives.ReadInt64LittleEndian(source);
        source = source[8..];
        return true;
    }

    private static bool TryReadSummaryF64(ref ReadOnlySpan<byte> source, out double value)
    {
        if (source.Length < 8)
        {
            value = 0;
            return false;
        }
        value = BinaryPrimitives.ReadDoubleLittleEndian(source);
        source = source[8..];
        return true;
    }

    private static bool TryReadSummaryString(ref ReadOnlySpan<byte> source, out string value)
    {
        value = string.Empty;
        if (!TryReadSummaryU32(ref source, out uint length) || length > source.Length)
            return false;
        ReadOnlySpan<byte> encoded = source[..(int)length];
        source = source[(int)length..];
        try
        {
            value = StrictSummaryUtf8.GetString(encoded);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        return !value.Contains('\r') && !value.Contains('\n') && !value.Contains('\t');
    }

    internal static bool TryParseAdaptiveProcessCpuRows(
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
}
