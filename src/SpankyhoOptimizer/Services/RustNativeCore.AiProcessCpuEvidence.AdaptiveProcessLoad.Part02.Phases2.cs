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

    internal static bool TryParseAdaptiveProcessCpuRowsPhase(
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

