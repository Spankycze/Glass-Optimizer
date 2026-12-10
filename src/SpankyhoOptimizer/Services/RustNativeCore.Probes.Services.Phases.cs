using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatusesPhase(
        IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < ServiceStatusBatchAbi || names == null) return null;
        string[] requested = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (requested.Length == 0)
            return new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
        if (requested.Length > 256) return null;

        int units = 0;
        foreach (string name in requested)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
                name.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
                return null;
            units += name.Length + 1;
        }
        if (units > 1024 * 1024) return null;

        var packed = new char[units];
        int offset = 0;
        foreach (string name in requested)
        {
            name.CopyTo(0, packed, offset, name.Length);
            offset += name.Length + 1;
        }

        GCHandle listHandle = GCHandle.Alloc(packed, GCHandleType.Pinned);
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_query_service_statuses_utf8(
                        listHandle.AddrOfPinnedObject(), units, requested.Length, buffer, capacity),
                    ref _serviceStatusQueryHint, 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var remaining = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, ServiceControllerStatus>(
                requested.Length, StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                int separator = line.LastIndexOf('\t');
                if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) ||
                    state > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                    return null;
                string name = line[..separator];
                if (!remaining.Remove(name)) return null;
                if (state != 0)
                    result.Add(name, (ServiceControllerStatus)state);
            }
            return remaining.Count == 0 ? result : null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
        finally { listHandle.Free(); }
    }
}

