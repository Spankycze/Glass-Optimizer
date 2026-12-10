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

    internal static IReadOnlyList<AutoServiceRow>? TryGetAutoServiceRowsPhase()
    {
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_auto_service_rows_utf8,
                    ref _autoServiceRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            if (bytes.Length == 0) return Array.Empty<AutoServiceRow>();
            if (bytes[^1] != (byte)'\n') return null;
            var rows = new List<AutoServiceRow>(32);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int lineStart = 0;
            while (lineStart < bytes.Length)
            {
                int newline = bytes.AsSpan(lineStart).IndexOf((byte)'\n');
                if (newline < 0) return null;
                ReadOnlySpan<byte> line = bytes.AsSpan(lineStart, newline);
                int tab = line.IndexOf((byte)'\t');
                if (tab <= 0 || line[(tab + 1)..].IndexOf((byte)'\t') >= 0) return null;
                if (!TryDecodeCatalogCell(line[..tab], out string? name) ||
                    !TryDecodeCatalogCell(line[(tab + 1)..], out string? imagePath) ||
                    name == null || name.Length == 0 || imagePath == null || !names.Add(name))
                    return null;
                rows.Add(new AutoServiceRow(name, imagePath));
                if (rows.Count > 65536) return null;
                lineStart += newline + 1;
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }
}
