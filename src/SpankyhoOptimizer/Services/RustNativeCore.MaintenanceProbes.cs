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

    /// Counts, and optionally removes, the files a temporary sweep may touch in
    /// one native pass.
    ///
    /// The managed traversal pays a metadata round trip per entry for flags,
    /// timestamp and length although the enumeration record carries all three, so
    /// the core decides from the record and never materialises the path list: the
    /// preview and the delete both report only counters. `false` means no verdict
    /// — a root the core will not open, a sweep the caller cancelled, or a tree
    /// deeper than the walk may descend — and then the caller keeps its own
    /// traversal, which is also the path that reports cancellation.
    ///
    /// The export has no sizing mode because `delete` makes it a mutation: a call
    /// that cannot receive its answer must not remove files and report nothing.
    internal static bool TrySweepTempFiles(
        string root, bool delete, TimeSpan minimumAge, int maxVisited, int maxDirectories,
        CancellationToken token, out TempSweepCounters counters)
    {
        counters = default;
        if (!IsAvailable || Version < TempSweepAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767 ||
            minimumAge < TimeSpan.Zero || maxVisited < 1 || maxDirectories < 1)
            return false;

        var cancelBox = new int[1];
        byte[] row = new byte[TempSweepRowBytes];
        GCHandle pinned = default;
        GCHandle rowPinned = default;
        CancellationTokenRegistration registration = default;
        try
        {
            pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            rowPinned = GCHandle.Alloc(row, GCHandleType.Pinned);
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint written = spanky_sweep_temp_files_utf8(
                root, delete ? 1 : 0, minimumAge.Ticks, maxVisited, maxDirectories,
                pinned.AddrOfPinnedObject(), rowPinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0 || written > row.Length - 1) return false;

            string text = Encoding.UTF8.GetString(row, 0, (int)written);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 8) return false;
            if (!TryParseUsageCell(cells[0], out long visited) ||
                !TryParseUsageCell(cells[1], out long eligible) ||
                !TryParseUsageCell(cells[2], out long removed) ||
                !TryParseUsageCell(cells[3], out long skipped) ||
                !TryParseUsageCell(cells[4], out long failed) ||
                !TryParseUsageCell(cells[5], out long eligibleBytes) ||
                !TryParseUsageCell(cells[6], out long removedBytes) ||
                !TryParseUsageCell(cells[7], out long truncated))
                return false;

            counters = new TempSweepCounters(visited, eligible, removed, skipped, failed,
                eligibleBytes, removedBytes, truncated != 0);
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

    /// One registry value as the native enumeration reported it.
    ///
    /// `Value` carries the same managed shape `RegistryKey.GetValue` produces for
    /// the kind, so callers classify a native row and a fallback row identically.
    internal readonly record struct RegistryValueRow(string Name, int Kind, object? Value);

    internal readonly record struct AudioEndpointId(bool IsOutput, string Id);

    /// Přečte existující Render/Capture endpointy FxProperties jedním native průchodem.
    /// Null znamená, že není spolehlivý verdikt a zůstává řízení u managed enumerace.
    internal static IReadOnlyList<AudioEndpointId>? TryReadAudioEndpoints(CancellationToken token)
    {
        if (!IsAvailable || Version < AudioEndpointsAbi) return null;
        token.ThrowIfCancellationRequested();

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_audio_endpoint_ids_utf8(
                    pinned.AddrOfPinnedObject(), buffer, capacity),
                ref _audioEndpointIdsHint, 1024 * 1024, out byte[] bytes);
            token.ThrowIfCancellationRequested();
            if (!read) return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<AudioEndpointId>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var endpoints = new List<AudioEndpointId>(lines.Length);
            foreach (string line in lines)
            {
                token.ThrowIfCancellationRequested();
                string[] cells = line.Split('\t');
                if (cells.Length != 2 || (cells[0] != "R" && cells[0] != "C")) return null;
                string? id = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(id) || id.Length > 255 || id.Contains('\\') ||
                    id.Any(char.IsControl) || !Guid.TryParse(id, out _))
                    return null;
                endpoints.Add(new AudioEndpointId(cells[0][0] == 'R', id!));
            }
            return endpoints;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    /// Reads every value of one registry key in a single native pass.
    ///
    /// The managed read opens a base key and a subkey, enumerates the names and
    /// then looks each name up again, roughly two registry calls per value.
    /// `RegEnumValueW` returns name, kind and data together, so one open plus one
    /// call per value covers the key. A null answer means no verdict: an
    /// unopenable key, a truncated enumeration or a value whose stored byte count
    /// contradicts its own type, where guessing would silently change a startup
    /// entry. Value order follows the enumeration, which is the order the
    /// managed name list uses.
    internal static IReadOnlyList<RegistryValueRow>? TryReadRegistryKeyValues(
        RegistryHive hive, RegistryView view, string subkey)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(subkey)) return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_key_values_utf8(
                        nativeHive, nativeView, subkey, buffer, capacity),
                    ref _registryKeyValuesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            var rows = new List<RegistryValueRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 3) return null;
                string? name = DecodeCell(cells[0]);
                if (name is null || !int.TryParse(cells[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int kind)) return null;
                if (!TryDecodeValue(kind, cells[2], out object? value)) return null;
                rows.Add(new RegistryValueRow(name, kind, value));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }

    /// Maps the managed hive and view onto the integers the registry exports
    /// accept. A combination outside that set answers false, so a caller reads
    /// managed rather than sending a code the ABI has no meaning for.
    private static bool TryNativeHiveView(RegistryHive hive, RegistryView view,
        out int nativeHive, out uint nativeView)
    {
        nativeHive = hive switch
        {
            RegistryHive.LocalMachine => 0,
            RegistryHive.CurrentUser => 1,
            RegistryHive.Users => 2,
            RegistryHive.ClassesRoot => 3,
            _ => -1,
        };
        nativeView = view switch
        {
            RegistryView.Default => 0,
            RegistryView.Registry64 => 1,
            RegistryView.Registry32 => 2,
            _ => 3,
        };
        return nativeHive >= 0 && nativeView <= 2;
    }

    /// One registry value the native core answered for, or the proof that the
    /// opened key does not carry it.
    internal readonly record struct RegistryValueReading(bool Present, int Kind, object? Value);

    /// Reads a single registry value through one key open and one query.
    ///
    /// The managed question "what is this value and what type is it" costs a
    /// base-key open, a value lookup, an enumeration of every value name to prove
    /// the name exists and a separate kind query — on a key such as
    /// `SYSTEM\CurrentControlSet\Control` that is dozens of registry calls to read
    /// one setting. `RegQueryValueExW` returns the type and the data of a named
    /// value together, so this read stays at two calls whatever the key holds.
    ///
    /// A null answer means no verdict — a key that could not be opened or stored
    /// bytes that contradict their own type — and the caller must fall back: an
    /// unreadable key reported as an absent value would let a policy overwrite a
    /// setting it never saw. `Present == false` is different, because there the
    /// key opened and simply does not carry the name.
    internal static RegistryValueReading? TryReadRegistryValue(
        RegistryHive hive, RegistryView view, string subkey, string name)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(subkey) || name is null) return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_value_utf8(
                        nativeHive, nativeView, subkey, name, buffer, capacity),
                    ref _registryValueHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // A present row always carries a tab, so a lone dash cannot be a
            // value whose data happens to look like the absence marker.
            if (text == "-\n") return new RegistryValueReading(false, 0, null);
            if (!text.EndsWith('\n')) return null;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 2 || !int.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int kind)) return null;
            if (!TryDecodeValue(kind, cells[1], out object? value)) return null;
            return new RegistryValueReading(true, kind, value);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }
}
