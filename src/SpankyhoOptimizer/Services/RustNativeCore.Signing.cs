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
    internal static int TryVerifyAuthenticode(string path, out string signer, out uint status)
    {
        signer = string.Empty;
        status = 0;
        if (!IsAvailable) return -2;
        byte[] buffer = new byte[(int)AuthenticodeSignerCapacity];
        int stage;
        try
        {
            stage = spanky_authenticode_verify(path, buffer, AuthenticodeSignerCapacity, out int raw);
            status = (uint)raw;
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
        if (stage != 0) return stage;
        int end = Array.IndexOf(buffer, (byte)0);
        signer = Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        return 0;
    }

    // 0 signed, 1 unsigned, negative values without a metadata verdict.
    internal static int TryReadAuthenticodeSignerMetadata(
        string path, out string signer, out uint status)
    {
        signer = string.Empty;
        status = 0;
        if (!IsAvailable) return -2;
        try
        {
            Span<byte> buffer = stackalloc byte[(int)AuthenticodeSignerCapacity];
            int stage = spanky_authenticode_signer_utf8(
                path, ref MemoryMarshal.GetReference(buffer), AuthenticodeSignerCapacity, out int raw);
            status = (uint)raw;
            if (stage != 0) return stage;
            int end = buffer.IndexOf((byte)0);
            if (end < 0) return -1;
            signer = Encoding.UTF8.GetString(buffer[..end]);
            return 0;
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
    }

    // 1 signed, 0 unsigned, -1/-2 without a verdict.
    internal static int TryProbeFileSigned(string path)
    {
        if (!IsAvailable) return -2;
        try
        {
            return spanky_probe_file_signed(path);
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
    }

    // 1 carries size, both timestamps and the physical file identity from one
    // handle; 0 is the file system answering that the path is absent; -1 means a
    // refused open proved nothing (locked file, directory, access-denied parent)
    // so the caller must keep its own stat-based verdict.
    internal static int TryReadFileMetadata(string path, out FileMetadataStamp stamp, out uint status)
    {
        stamp = default;
        status = 0;
        if (!IsAvailable) return -1;
        int stage;
        long length = 0;
        ulong creation = 0, lastWrite = 0, identity = 0;
        try
        {
            stage = spanky_get_file_metadata(path, out length, out creation,
                out lastWrite, out identity, out uint raw);
            status = raw;
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
        if (stage != 1) return stage;
        stamp = new FileMetadataStamp(true, DateTime.FromFileTimeUtc(unchecked((long)lastWrite)),
            length, DateTime.FromFileTimeUtc(unchecked((long)creation)), identity);
        return stage;
    }

    private static int _logTailHint = 64 * 1024;

    internal static bool TryReadLogTail(
        string path, int maxBytes, int maxLines, CancellationToken token, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (!IsAvailable || Version < LogTailAbi || string.IsNullOrEmpty(path) ||
            path.Length > 32_767 || path.Contains('\0') || maxLines <= 0 || maxLines > 100_000 ||
            maxBytes > 4 * 1024 * 1024)
            return false;
        token.ThrowIfCancellationRequested();

        int[] cancelBox = { 0 };
        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            int capacityLimit = Math.Max(4096, maxBytes) + 8 + 4 * maxLines;
            int hint = Math.Min(_logTailHint, capacityLimit);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_read_log_tail(
                    path, maxBytes, maxLines, handle.AddrOfPinnedObject(), buffer, capacity),
                ref hint, capacityLimit, out byte[] bytes);
            _logTailHint = Math.Max(_logTailHint, hint);
            token.ThrowIfCancellationRequested();
            return read && TryDecodeLogTailPayload(bytes, maxLines, out lines);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    private static bool TryDecodeLogTailPayload(byte[] bytes, int maxLines, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("LTL1"u8)) return false;
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4));
        if (count < 0 || count > maxLines) return false;
        var result = new string[count];
        int offset = 8;
        for (int index = 0; index < result.Length; index++)
        {
            if (bytes.Length - offset < 4) return false;
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
            offset += 4;
            if (length < 0 || length > bytes.Length - offset) return false;
            result[index] = Encoding.UTF8.GetString(bytes, offset, length);
            offset += length;
        }
        if (offset != bytes.Length) return false;
        lines = result;
        return true;
    }

    private const int JournalTailMaxBytes = 16 * 1024 * 1024;
    private static int _journalTailHint = 64 * 1024;

    internal static bool TryReadJournalTail(
        string path, int maxLines, CancellationToken token, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (!IsAvailable || Version < JournalTailAbi || string.IsNullOrEmpty(path) ||
            path.Length > 32_767 || path.Contains('\0') || maxLines <= 0 || maxLines > 100_000)
            return false;

        int[] cancelBox = { 0 };
        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            int capacityLimit = JournalTailMaxBytes + 8 + 4 * maxLines;
            int hint = Math.Min(_journalTailHint, capacityLimit);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_read_journal_tail(
                    path, maxLines, JournalTailMaxBytes, handle.AddrOfPinnedObject(), buffer, capacity),
                ref hint, capacityLimit, out byte[] bytes);
            _journalTailHint = Math.Max(_journalTailHint, hint);
            if (!read)
            {
                token.ThrowIfCancellationRequested();
                return false;
            }
            if (token.IsCancellationRequested && bytes.Length > 8)
                token.ThrowIfCancellationRequested();
            return TryDecodeLogTailPayload(bytes, maxLines, out lines);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    internal static bool? TryAreAllTrayIconsPromoted(CancellationToken token)
    {
        if (!IsAvailable || Version < TrayIconsAbi) return null;
        token.ThrowIfCancellationRequested();

        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        nint cancel = nint.Zero;
        try
        {
            if (token.CanBeCanceled)
            {
                int[] cancelBox = { 0 };
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
                cancel = handle.AddrOfPinnedObject();
            }
            int verdict = spanky_tray_icons_all_promoted(cancel);
            token.ThrowIfCancellationRequested();
            return verdict switch
            {
                1 => true,
                0 => false,
                _ => null,
            };
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    // The CIM exports are pure queries, so asking for the size first would run
    // the whole WMI enumeration twice. A buffer that already fits is the normal
    // case; only an oversized answer pays for the second round.
    private static int _cimRowsHint = CimRowsCapacity;

    private static string? ReadCimRows(Func<nint, nuint, nint> invoke)
    {
        if (!TryReadUtf8Snapshot(invoke, ref _cimRowsHint, 4 * 1024 * 1024, out byte[] bytes))
            return null;
        return Encoding.UTF8.GetString(bytes);
    }

    private static IReadOnlyList<(string Name, string ComponentId)>? ParseDisabledBindings(string text)
    {
        var result = new List<(string, string)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                string.IsNullOrWhiteSpace(fields[1]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                fields[1].Contains('\r') || fields[1].Contains('\n'))
                return null;
            result.Add((fields[0], fields[1]));
        }
        return result;
    }

    private const uint ModernizerServiceStateAbi = 0x000D6200;
    private static int _modernizerServiceStateHint = 64;

    internal readonly record struct ModernizerServiceState(
        bool LltdioManual, bool ArmouryPresent, bool ArmouryDisabled,
        int VendorPresent, int VendorTuned);

    internal static ModernizerServiceState? TryGetModernizerServiceState()
    {
        if (!IsAvailable || Version < ModernizerServiceStateAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_modernizer_service_state_utf8,
                    ref _modernizerServiceStateHint, 256, out byte[] bytes))
                return null;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            if (lines.Length != 2 || lines[1].Length != 0) return null;
            string[] fields = lines[0].Split('\t');
            if (fields.Length != 5 ||
                (fields[0] != "0" && fields[0] != "1") ||
                (fields[1] != "0" && fields[1] != "1") ||
                (fields[2] != "0" && fields[2] != "1") ||
                !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorPresent) ||
                !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorTuned) ||
                vendorTuned > vendorPresent || (fields[2] == "1" && fields[1] != "1"))
                return null;
            return new ModernizerServiceState(fields[0] == "1", fields[1] == "1",
                fields[2] == "1", vendorPresent, vendorTuned);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // The adapter snapshot gained the IPv4 unicast column and started asking the
    // kernel for gateway lists, so readers must not parse an older payload.
    private const uint AdapterSnapshotGatewaysAbi = 0x000D2F00;

    internal static IReadOnlyList<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>? TryGetMtuAdapterSnapshot()
    {
        if (!IsAvailable || Version < AdapterSnapshotGatewaysAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_mtu_adapter_snapshot_utf8(buffer, capacity),
                    ref _mtuAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 12 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields.Take(2).Any(x => x.Contains('\r') || x.Contains('\n')) ||
                        !uint.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint type) || !uint.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint up) || up > 1 ||
                        !ulong.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong speed) || !uint.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint mtu) ||
                        !uint.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv4Index) || !uint.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv6Index) ||
                        !uint.TryParse(fields[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ipv6UnicastCount) || ipv6UnicastCount > 256) return null;
                    string? gateway = string.IsNullOrWhiteSpace(fields[8]) ? null : fields[8];
                    if (gateway != null && (!System.Net.IPAddress.TryParse(gateway, out System.Net.IPAddress? parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || System.Net.IPAddress.Any.Equals(parsed))) return null;
                    string[] dns = fields[9].Length == 0 ? Array.Empty<string>() : fields[9].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (dns.Any(x => !System.Net.IPAddress.TryParse(x, out _))) return null;
                    string[] ipv4Unicast = fields[11].Length == 0 ? Array.Empty<string>() : fields[11].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (ipv4Unicast.Any(x => !System.Net.IPAddress.TryParse(x, out System.Net.IPAddress? address) ||
                        address!.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)) return null;
                    result.Add((fields[0], fields[1], type, up == 1, speed, mtu, ipv4Index, ipv6Index, gateway, dns, ipv6UnicastCount, ipv4Unicast));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>? TryGetProcessSnapshot(
        bool includeCounters, bool requireWorkingSet = false)
    {
        if (!IsAvailable) return null;
        try
        {
            int mode = includeCounters ? (requireWorkingSet ? 2 : 1) : 0;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks, int ThreadCount, bool WorkingSetReadable, bool CpuReadable)>? TryGetProcessCpuSnapshot(
        bool includeThreadCounts = true)
    {
        if (!IsAvailable) return null;
        try
        {
            // Mode 6 renders the same records without walking every thread in
            // the system, which is most of the cost of this snapshot.
            int mode = includeThreadCounts ? 3 : 6;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, int, bool, bool)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks) ||
                        !int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int threadCount) || threadCount < 0 ||
                        !uint.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint status) || (status & ~3u) != 0)
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks,
                        threadCount, (status & 1) != 0, (status & 2) != 0));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long PrivateBytes, ulong CpuTicks, long WorkingSetBytes)>?
        TryGetProcessUsageSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 5;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processUsageSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, long)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long privateBytes) || privateBytes < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks) ||
                        !long.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        fields[5] != "3")
                        return null;
                    result.Add((fields[0], id, privateBytes, cpuTicks, workingSet));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal const int ActivityProcessSnapshotTopCount = 30;

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? TryGetTopWorkingSetSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 4;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _topWorkingSetSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = Encoding.UTF8.GetString(bytes);
                if (text.Length == 0) return Array.Empty<(string, int, long)>();
                if (text[^1] != '\n') return null;
                var result = new List<(string, int, long)>(ActivityProcessSnapshotTopCount);
                ReadOnlySpan<char> remaining = text.AsSpan();
                while (!remaining.IsEmpty)
                {
                    int newline = remaining.IndexOf('\n');
                    if (newline < 0) return null;
                    ReadOnlySpan<char> line = remaining[..newline];
                    if (!line.IsEmpty && line[^1] == '\r') line = line[..^1];
                    if (line.IsEmpty)
                    {
                        remaining = remaining[(newline + 1)..];
                        continue;
                    }
                    int first = line.IndexOf('\t');
                    if (first <= 0) return null;
                    int second = line[(first + 1)..].IndexOf('\t');
                    if (second < 0) return null;
                    second += first + 1;
                    int third = line[(second + 1)..].IndexOf('\t');
                    if (third < 0) return null;
                    third += second + 1;
                    if (line[(third + 1)..].IndexOf('\t') >= 0 ||
                        !int.TryParse(line[(first + 1)..second], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(line[(second + 1)..third], NumberStyles.None, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(line[(third + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                        return null;
                    string name = line[..first].ToString();
                    if (string.IsNullOrWhiteSpace(name)) return null;
                    result.Add((name, id, workingSet));
                    remaining = remaining[(newline + 1)..];
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>?
        TryGetNamedProcessAggregate(IReadOnlySet<string> names, bool includeCounters)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_aggregate_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length, includeCounters ? 1 : 0),
                    ref _namedProcessAggregateHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, double)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count <= 0 ||
                        !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], count, workingSet, cpuTicks / 10_000_000d));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }

    internal static IReadOnlyList<(string Name, int Id)>? TryGetNamedProcessIds(IReadOnlySet<string> names)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_ids_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length),
                    ref _namedProcessIdsHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0) return null;
                    result.Add((fields[0], id));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }

    public static IReadOnlyList<DeviceInfo>? TryGetPresentDevices()
    {
        if (!IsAvailable) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_present_devices_utf8(buffer, capacity),
            ref _presentDevicesHint, allowEmpty: false);
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetUsbHidDeviceCandidates()
    {
        if (!IsAvailable || Version < PresentDeviceCandidateAbi) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_usb_hid_device_candidates_utf8(buffer, capacity),
            ref _usbHidDeviceCandidatesHint, allowEmpty: true);
    }

    internal static (int total, int enabled)? TryGetUsbHidPowerCounts()
    {
        if (!IsAvailable || Version < UsbHidPowerAbi) return null;
        try
        {
            if (spanky_get_usb_hid_power_counts(out uint total, out uint enabled) != 1 ||
                total > int.MaxValue || enabled > total)
                return null;
            return ((int)total, (int)enabled);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<DeviceInfo>? ReadPresentDevices(
        Func<nint, nuint, nint> read, ref int hintBytes, bool allowEmpty)
    {
        try
        {
            if (!TryReadUtf8Snapshot(read, ref hintBytes, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            var list = new List<DeviceInfo>(256);
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Split('\t');
                if (p.Length != 5 || !int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int problemCode)) return null;
                list.Add(new DeviceInfo(p[0], p[1], p[2], Present: true,
                    string.IsNullOrWhiteSpace(p[3]) ? "Unknown" : p[3], problemCode));
            }
            return list.Count == 0 && !allowEmpty ? null : list;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    public static IReadOnlyList<string>? TryGetDisconnectedUsbHidDeviceIds()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_disconnected_usb_hid_utf8(buffer, capacity),
                    ref _disconnectedUsbHidHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<string>();
                foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string id = raw.TrimEnd('\r');
                    if (!id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)) return null;
                    if (id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                    result.Add(id);
                }
                return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // wevtutil el is a child process whose whole output is text, so a locale or
    // layout change can stop the parse while the channels stay registered. One
    // EvtOpenChannelEnum pass answers the same question; null is no verdict and
    // keeps the caller on the process fallback instead of inventing an empty
    // channel list, which a maintenance action would read as "already clear".
    internal static IReadOnlyList<string>? TryGetEventLogChannels()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_event_log_channels_utf8(buffer, capacity),
                    ref _eventLogChannelsHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string channel = raw.TrimEnd('\r');
                if (channel.Length == 0 || channel.Length > 256) return null;
                if (channel.Contains('\t') || channel.Contains('\r') || channel.Contains('\0')) return null;
                result.Add(channel);
            }
            if (result.Count == 0) return null;
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal readonly record struct WindowsUpdateErrorSummary(int Count, string LastError);

    internal static WindowsUpdateErrorSummary? TryGetWindowsUpdateErrors()
    {
        if (!IsAvailable || Version < WindowsUpdateErrorsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_windows_update_errors_utf8,
                    ref _windowsUpdateErrorsHint, 256 * 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            int separator = text.IndexOf('\n');
            if (separator <= 0 ||
                !int.TryParse(text.AsSpan(0, separator), out int count) || count is < 0 or > 80)
                return null;
            return new WindowsUpdateErrorSummary(count, text[(separator + 1)..]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    // The channel list was one enumerator but clearing stayed one child process
    // per channel, so a sweep over the registered channels cost hundreds of
    // launches. `EvtClearLog` with no session and no backup file is exactly what
    // `wevtutil cl` calls, so the Win32 code answers with the verdict the exit
    // code used to carry. False means NativeCore did not answer at all and the
    // caller keeps its process fallback.
    private const uint EventLogClearAbi = 0x000D3100;

    internal static bool TryClearEventLogChannel(string? channel, out int code)
    {
        code = -1;
        if (!IsAvailable || Version < EventLogClearAbi) return false;
        if (string.IsNullOrEmpty(channel)) return false;
        try
        {
            code = spanky_clear_event_log(channel);
            return code != -1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // pnputil /enum-devices /disconnected costs a child process on every read
    // and its text layout is locale dependent, so the filter parse can silently
    // stop matching while the devices remain. One SetupAPI pass over the present
    // and all-devnode sets answers the same question; null keeps the caller on
    // the process fallback instead of inventing an empty device list.
    internal static IReadOnlyList<string>? TryGetDisconnectedDevices(string? classFilter)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_disconnected_devices_utf8(classFilter, buffer, capacity),
                    ref _disconnectedDevicesHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string id = raw.TrimEnd('\r');
                if (!id.Contains('\\') || id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                result.Add(id);
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    public static bool TryRemoveDisconnectedUsbHidDevice(string instanceId, out int error)
    {
        error = -1;
        if (!IsAvailable) return false;
        try
        {
            int result = spanky_remove_disconnected_usb_hid_device(instanceId);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The full inventory walk is bounded by a flag the native loop reads once
    // per device, so a caller that abandons the read does not need a child
    // process to kill: the walk stops by itself and reports no verdict.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDriverInventory(
        CancellationToken token = default)
    {
        if (!IsAvailable || Version < DriverInventoryCancelAbi) return null;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_driver_inventory_utf8(cancelAddress, buffer, capacity),
                ref _driverInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    // A single GPU name or disk-driver map must not rebuild driver metadata for
    // every present device, so the same rows are read through a class filter.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDeviceInventory(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < RowCategoryAbi) return null;
        try
        {
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetPresentDevicesByClass(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < RowCategoryAbi) return null;
        try
        {
            var rows = ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token, useInstanceIdForMissingName: false);
            if (rows is null) return null;
            return rows.Select(row => new DeviceInfo(row.Item1, row.Item3, row.Item2,
                Present: true, row.Item4, row.Item10)).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // The Debloater group of a package is decided from its name alone, and the
    // rows that carry the name are already enumerated, so the label is answered
    // natively. Its floor is the shared RowCategoryAbi beside the driver
    // classifier. `System` is not answered: it is the protection verdict, and a
    // protection rule must stay readable in the managed caller that enforces it.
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
