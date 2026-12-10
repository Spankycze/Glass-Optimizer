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
    private const uint NtfsCompressionAbi = 0x000D3200;

    /// Counters for one NTFS compression sweep over a directory tree.
    internal readonly record struct NtfsCompressionSweep(
        long Entries, long Applied, long Already, long Skipped, long Failed, int LastError);

    /// Sets or clears the NTFS compression state of every entry under `root`.
    ///
    /// `compact.exe /C|/U /S:"root" /I /Q "root\*"` is not a volume call: it is
    /// one `FSCTL_SET_COMPRESSION` per entry, so NativeCore makes the same pass
    /// without a child process and without the tool's own traversal. `false`
    /// means no verdict — a root that could not be inspected or is itself a
    /// link, a sweep the caller cancelled, or a tree the walk refused to cover
    /// partially — and then the caller keeps the tool. `Failed` mirrors the
    /// tool's `/I`: an entry that could not be touched is counted, not fatal,
    /// and `Skipped` counts the reparse points the tool likewise leaves alone.
    ///
    /// The export has no sizing mode, because a query must not run a mutation
    /// it cannot report; the row is bounded, so one fixed buffer is enough.
    internal static bool TrySetNtfsCompression(
        string root, bool compress, CancellationToken token, out NtfsCompressionSweep sweep)
    {
        sweep = default;
        if (!IsAvailable || Version < NtfsCompressionAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;

        var cancelBox = new int[1];
        byte[] row = new byte[NtfsCompressionRowBytes];
        GCHandle pinned = default;
        GCHandle rowPinned = default;
        CancellationTokenRegistration registration = default;
        try
        {
            pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            rowPinned = GCHandle.Alloc(row, GCHandleType.Pinned);
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint written = spanky_set_ntfs_compression(
                root, compress ? 1 : 0, pinned.AddrOfPinnedObject(),
                rowPinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0 || written > row.Length - 1) return false;

            string text = Encoding.UTF8.GetString(row, 0, (int)written);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6) return false;
            if (!TryParseUsageCell(cells[0], out long entries) ||
                !TryParseUsageCell(cells[1], out long applied) ||
                !TryParseUsageCell(cells[2], out long already) ||
                !TryParseUsageCell(cells[3], out long skipped) ||
                !TryParseUsageCell(cells[4], out long failed) ||
                // The producer carries a Win32/HRESULT code in a u32, and the
                // failure path of a real sweep is exactly when that code is
                // non-zero. Parsing it as Int32 refused every value from
                // 0x80000000 up, so the completed sweep was thrown away and the
                // caller fell back to compact.exe after NativeCore had already
                // compressed the entries.
                !uint.TryParse(cells[5], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out uint lastErrorValue))
                return false;

            int lastError = unchecked((int)lastErrorValue);
            sweep = new NtfsCompressionSweep(entries, applied, already, skipped, failed, lastError);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            if (rowPinned.IsAllocated) rowPinned.Free();
            if (pinned.IsAllocated) pinned.Free();
        }
    }

    /// One temporary-file sweep as the core's single enumeration pass reported it.
    internal readonly record struct TempSweepCounters(
        long Visited, long Eligible, long Removed, long Skipped, long Failed,
        long EligibleBytes, long RemovedBytes, bool Truncated);

    private const uint TempSweepAbi = 0x000D7E00;

    /// Bounded row: eight counters of at most twenty digits, seven tabs, newline
    /// and NUL. It is the same bound the core proves for one sweep row.
    private const int TempSweepRowBytes = 8 * 20 + 7 + 2;


    /// One registry value as the native enumeration reported it.
    ///
    /// `Value` carries the same managed shape `RegistryKey.GetValue` produces for
    /// the kind, so callers classify a native row and a fallback row identically.
    internal readonly record struct RegistryValueRow(string Name, int Kind, object? Value);

    internal readonly record struct AudioEndpointId(bool IsOutput, string Id);


    /// One registry value the native core answered for, or the proof that the
    /// opened key does not carry it.
    internal readonly record struct RegistryValueReading(bool Present, int Kind, object? Value);

}
