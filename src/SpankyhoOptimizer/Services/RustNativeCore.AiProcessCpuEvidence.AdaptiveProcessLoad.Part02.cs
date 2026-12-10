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

        return TryParseAdaptiveProcessLoadSummaryTailPhase(ref bytes, retainedBuffer, targetBuffer, out summary, processCount, threadCount, comparableCount, invalidDeltas, reusedNames, nativeNames, foregroundProcess, topProcess, totalPercent, topPercent, duplicateCandidates, flags);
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
        return TryParseAdaptiveProcessCpuRowsPhase(bytes, out rows);
    }
}
