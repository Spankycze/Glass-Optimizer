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
}
