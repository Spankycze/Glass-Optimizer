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
    internal readonly record struct InstalledAppRow(
        string Name,
        string FullName,
        string FamilyName,
        string DisplayName,
        string PublisherDisplayName,
        string PublisherId,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal readonly record struct InstalledPackageRow(
        string Name,
        bool IsFramework,
        bool IsResourcePackage,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal static bool TryGetInstalledAppRows(
        bool includeDetails, CancellationToken token, out InstalledAppRow[] rows)
    {
        rows = Array.Empty<InstalledAppRow>();
        if (!IsAvailable || Version < InstalledAppInventoryAbi) return false;
        token.ThrowIfCancellationRequested();

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_installed_app_rows_utf8(
                        includeDetails ? 1 : 0, cancelAddress, buffer, capacity),
                    ref _installedAppRowsHint, 8 * 1024 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length == 0) return true;
            if (!text.EndsWith('\n')) return false;
            string[] lines = text.Split('\n');
            if (lines[^1].Length != 0 || lines.Length - 1 > 4096) return false;
            var parsed = new List<InstalledAppRow>(lines.Length - 1);
            for (int index = 0; index < lines.Length - 1; index++)
            {
                string[] cells = lines[index].Split('\t');
                if (cells.Length != 8) return false;
                string? name = DecodeCell(cells[0]);
                string? fullName = DecodeCell(cells[1]);
                string? familyName = DecodeCell(cells[2]);
                string? displayName = DecodeCell(cells[3]);
                string? publisherDisplayName = DecodeCell(cells[4]);
                string? publisherId = DecodeCell(cells[5]);
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(fullName) ||
                    familyName is null || displayName is null ||
                    publisherDisplayName is null || publisherId is null)
                    return false;
                string? root = DecodeCell(cells[6]);
                string? logo = DecodeCell(cells[7]);
                parsed.Add(new InstalledAppRow(
                    name, fullName, familyName, displayName, publisherDisplayName, publisherId,
                    string.IsNullOrEmpty(root) ? null : root,
                    string.IsNullOrEmpty(logo) ? null : logo));
            }
            rows = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    internal static bool TryFindInstalledPackage(
        string fullName, bool allUsers, bool includeDetails, out InstalledPackageRow? package)
    {
        package = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(fullName) || fullName.Length > 32_767 ||
            fullName.IndexOf('\0') >= 0)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_find_installed_package_utf8(
                        fullName, allUsers ? 1 : 0, includeDetails ? 1 : 0, buffer, capacity),
                    ref _installedPackageHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 5 || cells[1].Length != 1 || cells[2].Length != 1 ||
                (cells[1][0] != '0' && cells[1][0] != '1') ||
                (cells[2][0] != '0' && cells[2][0] != '1'))
                return false;
            string? name = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(name)) return false;
            string? root = DecodeCell(cells[3]);
            string? logo = DecodeCell(cells[4]);
            package = new InstalledPackageRow(
                name, cells[1][0] == '1', cells[2][0] == '1',
                string.IsNullOrEmpty(root) ? null : root,
                string.IsNullOrEmpty(logo) ? null : logo);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryResolveInstalledAppLogo(
        string? root, string? relative, out string? path)
    {
        path = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767 ||
            (relative?.Length ?? 0) > 32_767 || root.IndexOf('\0') >= 0 ||
            (relative is not null && relative.IndexOf('\0') >= 0))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_resolve_installed_app_logo_utf8(
                        root, relative ?? string.Empty, buffer, capacity),
                    ref _installedAppLogoHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 1) return false;
            string? resolved = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(resolved)) return false;
            path = resolved;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    /// Turns one encoded data cell back into the managed value shape. Integer
    /// kinds arrive as decimal text; an `x`-prefixed cell there means the stored
    /// byte count did not match the declared type, which has no faithful managed
    /// equivalent and therefore refuses an answer instead of zero-padding.
    private static bool TryDecodeValue(int kind, string cell, out object? value)
    {
        value = null;
        switch (kind)
        {
            case 1:
            case 2:
                value = DecodeCell(cell) ?? string.Empty;
                return true;
            // SYMBOLIC_LINK_VALUE nese cíl odkazu, ale RegistryKey.GetValue ho
            // vrací jako null, tedy žádnou hodnotu. Hex text by se tvářil jako
            // načtený obsah a srovnání nebo rollback by počítal s daty, která
            // .NET nikdy nedá.
            case 6:
                return true;
            case 7:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<string>(); return true; }
                string[] parts = SplitMultiCell(cell);
                var texts = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    texts[i] = DecodeCell(parts[i]) ?? string.Empty;
                value = texts;
                return true;
            // An `x` cell under an integer kind means the stored byte count
            // contradicted the declared type, so refuse instead of padding.
            // The core writes the raw unsigned bit pattern, while the managed
            // reader hands a DWORD back as Int32, so a value at or above 2^31
            // - such as the 0xFFFFFFFF a flag or a color often stores - has to
            // arrive through the unsigned parse and wrap like the runtime does.
            // Parsing it signed would refuse the whole key instead.
            case 4:
                if (!uint.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out uint dword))
                    return false;
                value = unchecked((int)dword);
                return true;
            case 11:
                if (!ulong.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong qword))
                    return false;
                value = unchecked((long)qword);
                return true;
            default:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<byte>(); return true; }
                if (cell.Length > 1 && cell[0] == 'x' &&
                    TryHexBytes(cell[1..], out byte[] raw))
                {
                    value = raw;
                    return true;
                }
                value = DecodeCell(cell);
                return value is not null;
        }
    }

    private static bool TryHexBytes(string text, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (text.Length % 2 != 0) return false;
        var result = new byte[text.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            int high = HexDigit(text[i * 2]);
            int low = HexDigit(text[i * 2 + 1]);
            if (high < 0 || low < 0) return false;
            result[i] = (byte)((high << 4) | low);
        }
        bytes = result;
        return true;
    }

    private static int HexDigit(char c) =>
        c is >= '0' and <= '9' ? c - '0'
        : c is >= 'a' and <= 'f' ? c - 'a' + 10
        : c is >= 'A' and <= 'F' ? c - 'A' + 10
        : -1;

    /// Company, product and file version of one executable, read natively.
    ///
    /// The managed reader walks the same version resource but marshals every
    /// string separately; one call returns the three the UI actually shows. A
    /// null field means the resource has no such string, which the managed
    /// reader also reports as null, so callers keep their own wording. A false
    /// answer means no verdict, so the caller keeps its own reader.
}
