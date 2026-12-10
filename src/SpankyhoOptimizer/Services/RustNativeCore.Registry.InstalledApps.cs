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
        return TryGetInstalledAppRowsPhase(includeDetails, token, out rows);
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
        return TryDecodeValuePhase(kind, cell, out value);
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
