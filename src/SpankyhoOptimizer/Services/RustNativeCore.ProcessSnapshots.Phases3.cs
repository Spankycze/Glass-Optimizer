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

    internal static IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>?
        TryGetNamedProcessAggregatePhase(IReadOnlySet<string> names, bool includeCounters)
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
}

