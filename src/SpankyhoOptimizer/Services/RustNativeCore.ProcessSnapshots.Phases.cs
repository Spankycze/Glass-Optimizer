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

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? TryGetTopWorkingSetSnapshotPhase()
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
}

