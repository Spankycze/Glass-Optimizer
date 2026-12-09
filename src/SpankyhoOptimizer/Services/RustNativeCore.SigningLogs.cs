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
}
