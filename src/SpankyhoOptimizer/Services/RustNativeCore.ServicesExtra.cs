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
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_service_registry_utf8(
                        service, (uint)fields, buffer, capacity),
                    ref _serviceRegistryHint, 64 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return null;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6 || cells[0] != service) return null;
            // The row is emitted in the documented order: name, ImagePath,
            // Type, Start, Enum\Count, Parameters\ServiceDll. Reading the last
            // two cells as one another makes every DWORD look like a path and
            // every path like a DWORD, so the field-presence check below
            // rejected the row and the managed chain re-read the whole key.
            if (!TryReadServiceRegistryCell(cells[1], out string? imagePath) ||
                !TryReadServiceRegistryNumber(cells[2], out int? type) ||
                !TryReadServiceRegistryNumber(cells[3], out int? start) ||
                !TryReadServiceRegistryNumber(cells[4], out int? enumCount) ||
                !TryReadServiceRegistryCell(cells[5], out string? serviceDll))
                return null;
            // A column may only carry data when its bit was requested. The
            // reverse is not required: an absent value is a real answer, and
            // on this machine 728 of 776 service keys lack either the Enum or
            // the Parameters subkey, so demanding that every requested field
            // answered discarded the row and made the caller re-read the key
            // it had just paid for. Callers still guard the fields they need,
            // and a value stored in another form comes back absent, not wrong.
            if (((fields & ServiceRegistryFields.ImagePath) == 0 && imagePath != null) ||
                ((fields & ServiceRegistryFields.Type) == 0 && type != null) ||
                ((fields & ServiceRegistryFields.Start) == 0 && start != null) ||
                ((fields & ServiceRegistryFields.EnumCount) == 0 && enumCount != null) ||
                ((fields & ServiceRegistryFields.ServiceDll) == 0 && serviceDll != null))
                return null;
            return new ServiceRegistryRow(service, imagePath, type, start, enumCount, serviceDll);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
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
        services = Array.Empty<ServiceInfo>();
        if (!IsAvailable || Version < ServiceCatalogAbi) return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_service_catalog_utf8(buffer, capacity),
                    ref _serviceCatalogHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            if (bytes.Length == 0) return true;
            if (bytes[^1] != (byte)'\n') return false;
            var list = new List<ServiceInfo>(512);
            int lineStart = 0;
            while (lineStart < bytes.Length)
            {
                int newline = bytes.AsSpan(lineStart).IndexOf((byte)'\n');
                if (newline < 0) return false;
                ReadOnlySpan<byte> line = bytes.AsSpan(lineStart, newline);
                int first = line.IndexOf((byte)'\t');
                if (first <= 0) return false;
                int second = line[(first + 1)..].IndexOf((byte)'\t');
                if (second < 0) return false;
                second += first + 1;
                if (second == first + 1) return false;
                int third = line[(second + 1)..].IndexOf((byte)'\t');
                if (third < 0) return false;
                third += second + 1;
                if (third == second + 1 || line[(third + 1)..].IndexOf((byte)'\t') >= 0)
                    return false;
                if (!TryDecodeCatalogCell(line[..first], out string? name) ||
                    !TryDecodeCatalogCell(line[(second + 1)..third], out string? displayName) ||
                    !TryDecodeCatalogCell(line[(third + 1)..], out string? imagePath) ||
                    name == null || name.Length == 0 || displayName == null || imagePath == null ||
                    !Utf8Parser.TryParse(line[(first + 1)..second], out int startType, out int consumed) ||
                    consumed != second - first - 1)
                    return false;
                list.Add(new ServiceInfo(name, displayName, startType, imagePath));
                lineStart += newline + 1;
            }
            services = list.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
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
        usage = default;
        if (!IsAvailable || string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_directory_usage_utf8(
                        root, cancelAddress, buffer, capacity),
                    ref _directoryUsageHint, 4 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6) return false;
            if (!TryParseUsageCell(cells[0], out long files) ||
                !TryParseUsageCell(cells[1], out long totalBytes) ||
                !TryParseUsageCell(cells[2], out long directories) ||
                !TryParseUsageCell(cells[3], out long reparseSkipped) ||
                !TryParseUsageCell(cells[4], out long errors) ||
                !TryParseUsageCell(cells[5], out long depthLimited) ||
                depthLimited != 0)
                return false;

            usage = new DirectoryUsage(files, totalBytes, directories, reparseSkipped, errors);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    private static bool TryParseUsageCell(string cell, out long value) =>
        long.TryParse(cell, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value);
}
