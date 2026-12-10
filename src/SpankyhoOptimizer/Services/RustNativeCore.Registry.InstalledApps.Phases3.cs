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

    internal static bool TryFindInstalledPackagePhase(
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
}

