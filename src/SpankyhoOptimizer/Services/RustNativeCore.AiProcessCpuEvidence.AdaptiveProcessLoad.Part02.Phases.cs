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

    internal static bool TryParseAdaptiveProcessLoadSummaryTailPhase(ref ReadOnlySpan<byte> bytes, byte[]? retainedBuffer, AdaptiveProcessLoadTarget[]? targetBuffer, out AdaptiveProcessLoadSummary summary, int processCount, int threadCount, int comparableCount, int invalidDeltas, int reusedNames, int nativeNames, string foregroundProcess, string topProcess, double totalPercent, double topPercent, int duplicateCandidates, uint flags)
    {
        summary = default!;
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
}

