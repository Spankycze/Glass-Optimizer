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
    internal static bool TryClassifyInstalledApp(string packageName, out int category)
    {
        category = -1;
        if (!IsAvailable || string.IsNullOrEmpty(packageName) ||
            Version < RowCategoryAbi) return false;
        try
        {
            int result = spanky_classify_installed_app(packageName);
            if (result is < 0 or > 5) return false;
            category = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [Flags]
    internal enum ServiceRegistryFields
    {
        ImagePath = 0x1,
        Type = 0x2,
        Start = 0x4,
        EnumCount = 0x8,
        ServiceDll = 0x10,
        All = ImagePath | Type | Start | EnumCount | ServiceDll,
    }

    internal readonly record struct ServiceRegistryRow(
        string Name, string? ImagePath, int? Type, int? Start, int? EnumCount, string? ServiceDll);

    // One service configuration read costs the managed path up to six registry
    // transitions plus a RegistryKey object per subkey, and the safety policy
    // needs "absent" apart from "empty". The export answers every requested
    // field in one call; null means no verdict and the caller keeps its
    // managed read, so this never invents a value the key does not have.
    internal static ServiceRegistryRow? TryReadServiceRegistry(
        string service, ServiceRegistryFields fields)
    {
        if (!IsAvailable || string.IsNullOrEmpty(service) || service.Length > 255 ||
            fields == 0 || (fields & ~ServiceRegistryFields.All) != 0)
            return null;
        return TryReadServiceRegistryPhase(service, fields);
    }

    internal readonly record struct AutoServiceRow(string Name, string ImagePath);

    internal static IReadOnlyList<AutoServiceRow>? TryGetAutoServiceRows()
    {
        if (!IsAvailable || Version < AutoServiceRowsAbi) return null;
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

    internal static bool TryReadServiceCatalog(out ServiceInfo[] services)
    {
        return TryReadServiceCatalogPhase(out services);
    }

    private static bool TryDecodeCatalogCell(ReadOnlySpan<byte> cell, out string? value)
    {
        value = null;
        if (cell.SequenceEqual("-"u8)) return false;
        if (cell.SequenceEqual("~"u8)) { value = string.Empty; return true; }
        value = Encoding.UTF8.GetString(cell);
        if (value.IndexOf('^') >= 0) value = DecodeCell(value);
        return value != null;
    }

    // `-` absent, `~` present but empty, `^` escapes a literal leading sigil.
    private static bool TryReadServiceRegistryCell(string cell, out string? value)
    {
        value = cell switch
        {
            "-" => null,
            "~" => string.Empty,
            ['^', ..var rest] => rest,
            _ => cell,
        };
        return true;
    }

    // Registry DWORDs are unsigned, so the whole 0..4294967295 range is legal
    // content. Parsing as Int32 rejected anything above 2^31 and threw the
    // entire row away, which is exactly the silent fallback this export exists
    // to avoid; the value is reinterpreted with the same two's complement the
    // Win32 API hands to callers reading it as a signed LONG.
    private static bool TryReadServiceRegistryNumber(string cell, out int? value)
    {
        if (cell == "-") { value = null; return true; }
        if (!uint.TryParse(cell, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out uint parsed))
        { value = null; return false; }
        value = unchecked((int)parsed);
        return true;
    }

    /// Aggregate totals for one rooted, reparse-safe recursive directory walk.
    internal readonly record struct DirectoryUsage(
        long Files, long Bytes, long Directories, long ReparseSkipped, long Errors);

    /// Reads recursive directory usage in a single native pass.
    ///
    /// The managed scan paid three metadata round trips per file — enumeration,
    /// reparse check and length stat — although the directory record already
    /// carries attributes and size. A row is accepted only when the walk stayed
    /// inside its depth cap; every other answer leaves the caller's traversal in
    /// charge, which is also the path that reports cancellation.
    internal static bool TryGetDirectoryUsage(
        string root, CancellationToken token, out DirectoryUsage usage)
    {
        return TryGetDirectoryUsagePhase(root, token, out usage);
    }

    private static bool TryParseUsageCell(string cell, out long value) =>
        long.TryParse(cell, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value);
}
