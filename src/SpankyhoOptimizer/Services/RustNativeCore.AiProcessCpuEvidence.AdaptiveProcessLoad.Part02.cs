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
