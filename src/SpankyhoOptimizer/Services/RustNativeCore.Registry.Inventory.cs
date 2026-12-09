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
    internal readonly record struct NativeVersionInfo(
        string? CompanyName, string? ProductVersion, string? FileVersion);

    internal static bool TryGetVersionInfo(string path, out NativeVersionInfo info)
    {
        info = default;
        if (!IsAvailable || string.IsNullOrWhiteSpace(path) || path.Length > 32_767)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_version_info_utf8(path, buffer, capacity),
                    ref _versionInfoHint, 8 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 3) return false;
            string? company = DecodeCell(cells[0]);
            string? product = DecodeCell(cells[1]);
            string? file = DecodeCell(cells[2]);
            info = new NativeVersionInfo(company, product, file);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
    }

    // Both row classifiers - the driver group the kernel already had the class and
    // description for, and the Debloater group of a package name - shipped in the
    // same core, so one floor covers them and a retirement removes both at once.
    // The row width is part of the contract: a kernel that predates the columns
    // yields no inventory rather than an ungrouped one.
    private const uint RowCategoryAbi = 0x000D3400;
    private const uint PresentDeviceCandidateAbi = 0x000D6300;
    private const uint UsbHidPowerAbi = 0x000D6F00;
    private const uint InventoryHealthCountsAbi = 0x000D7200;
    private const uint WindowsUpdateErrorsAbi = 0x000D7300;

    // The full walk now takes the cancel flag as its first argument. A kernel
    // that predates it must answer no verdict rather than be called with an
    // argument it would read as the buffer.
    private const uint DriverInventoryCancelAbi = 0x000D3900;

    private static IReadOnlyList<(string, string, string, string, string, string, long, string, bool, int, string)>
        ParseDriverInventoryRows(Func<nint, nuint, nint> read, ref int hintBytes,
            CancellationToken token, bool useInstanceIdForMissingName = true)    {
        if (!TryReadUtf8Snapshot(read, ref hintBytes, 32 * 1024 * 1024, out byte[] bytes))
            return null;
        var result = new List<(string, string, string, string, string, string, long, string, bool, int, string)>();
        foreach (string rawLine in Encoding.UTF8.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            token.ThrowIfCancellationRequested();
            string[] fields = rawLine.TrimEnd('\r').Split('\t');
            if (fields.Length != 11 || string.IsNullOrWhiteSpace(fields[0]) ||
                !long.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out long dateFileTime) || dateFileTime < 0 ||
                (fields[8] != "0" && fields[8] != "1") ||
                !int.TryParse(fields[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out int errorCode) || fields[10].Length == 0)
                return null;
            result.Add((fields[0],
                fields[2].Length == 0 && useInstanceIdForMissingName ? fields[0] : fields[2],
                fields[1], string.IsNullOrWhiteSpace(fields[3]) ? "Unknown" : fields[3],
                fields[4], fields[5], dateFileTime, fields[7], fields[8] == "1", errorCode,
                fields[10]));
        }
        return result;
    }

    internal static IReadOnlyList<(bool Present, int ProblemCode)>? TryGetPnpCoverage(
        CancellationToken token = default)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_pnp_coverage_utf8(buffer, capacity),
                    ref _pnpCoverageHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(bool, int)>(256);
                foreach (string line in Encoding.UTF8.GetString(bytes)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    token.ThrowIfCancellationRequested();
                    string[] fields = line.Split('\t');
                    if (fields.Length != 3 || fields[0].Length == 0 ||
                        !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int problem) ||
                        (fields[1] != "0" && fields[1] != "1")) return null;
                    result.Add((fields[1] == "1", problem));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    /// One `powercfg` alias and the GUID it names.
}
