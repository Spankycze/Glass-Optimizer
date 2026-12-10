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

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks, int ThreadCount, bool WorkingSetReadable, bool CpuReadable)>? TryGetProcessCpuSnapshotPhase(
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
}

