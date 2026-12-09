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
    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>? TryGetProcessSnapshot(
        bool includeCounters, bool requireWorkingSet = false)
    {
        if (!IsAvailable) return null;
        try
        {
            int mode = includeCounters ? (requireWorkingSet ? 2 : 1) : 0;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks, int ThreadCount, bool WorkingSetReadable, bool CpuReadable)>? TryGetProcessCpuSnapshot(
        bool includeThreadCounts = true)
    {
        if (!IsAvailable) return null;
        try
        {
            // Mode 6 renders the same records without walking every thread in
            // the system, which is most of the cost of this snapshot.
            int mode = includeThreadCounts ? 3 : 6;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, int, bool, bool)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks) ||
                        !int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int threadCount) || threadCount < 0 ||
                        !uint.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint status) || (status & ~3u) != 0)
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks,
                        threadCount, (status & 1) != 0, (status & 2) != 0));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long PrivateBytes, ulong CpuTicks, long WorkingSetBytes)>?
        TryGetProcessUsageSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 5;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processUsageSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, long)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long privateBytes) || privateBytes < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks) ||
                        !long.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        fields[5] != "3")
                        return null;
                    result.Add((fields[0], id, privateBytes, cpuTicks, workingSet));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal const int ActivityProcessSnapshotTopCount = 30;

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? TryGetTopWorkingSetSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 4;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _topWorkingSetSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = Encoding.UTF8.GetString(bytes);
                if (text.Length == 0) return Array.Empty<(string, int, long)>();
                if (text[^1] != '\n') return null;
                var result = new List<(string, int, long)>(ActivityProcessSnapshotTopCount);
                ReadOnlySpan<char> remaining = text.AsSpan();
                while (!remaining.IsEmpty)
                {
                    int newline = remaining.IndexOf('\n');
                    if (newline < 0) return null;
                    ReadOnlySpan<char> line = remaining[..newline];
                    if (!line.IsEmpty && line[^1] == '\r') line = line[..^1];
                    if (line.IsEmpty)
                    {
                        remaining = remaining[(newline + 1)..];
                        continue;
                    }
                    int first = line.IndexOf('\t');
                    if (first <= 0) return null;
                    int second = line[(first + 1)..].IndexOf('\t');
                    if (second < 0) return null;
                    second += first + 1;
                    int third = line[(second + 1)..].IndexOf('\t');
                    if (third < 0) return null;
                    third += second + 1;
                    if (line[(third + 1)..].IndexOf('\t') >= 0 ||
                        !int.TryParse(line[(first + 1)..second], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(line[(second + 1)..third], NumberStyles.None, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(line[(third + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                        return null;
                    string name = line[..first].ToString();
                    if (string.IsNullOrWhiteSpace(name)) return null;
                    result.Add((name, id, workingSet));
                    remaining = remaining[(newline + 1)..];
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>?
        TryGetNamedProcessAggregate(IReadOnlySet<string> names, bool includeCounters)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_aggregate_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length, includeCounters ? 1 : 0),
                    ref _namedProcessAggregateHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, double)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], count, workingSet, cpuTicks / 10_000_000d));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }

    internal static IReadOnlyList<(string Name, int Id)>? TryGetNamedProcessIds(IReadOnlySet<string> names)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_ids_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length),
                    ref _namedProcessIdsHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0) return null;
                    result.Add((fields[0], id));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }
}
