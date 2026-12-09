using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryShouldPersistStartupDeltaBaseline(
        bool committedPresent,
        int committedCount,
        int currentCount,
        DateTime committedUtc,
        DateTime nowUtc,
        bool sequenceEqual,
        out bool shouldPersist)
    {
        shouldPersist = true;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_should_persist_delta_baseline(
                (byte)(committedPresent ? 1 : 0),
                committedCount,
                currentCount,
                committedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(sequenceEqual ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            shouldPersist = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    private static byte[] EncodeStartupDeltaRows(IReadOnlyList<StartupEntry> entries)
    {
        using var ms = new MemoryStream(Math.Max(64, entries.Count * 64));
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)entries.Count);
        ms.Write(lenBuf);

        foreach (var item in entries)
        {
            ms.WriteByte((byte)(item.Enabled ? 1 : 0));

            byte[] idBytes = Encoding.UTF8.GetBytes(item.Id ?? string.Empty);
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)idBytes.Length);
            ms.Write(lenBuf);
            ms.Write(idBytes);

            byte[] cmdBytes = Encoding.UTF8.GetBytes(item.Command ?? string.Empty);
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)cmdBytes.Length);
            ms.Write(lenBuf);
            ms.Write(cmdBytes);

            if (item.FilePath is null)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, uint.MaxValue);
                ms.Write(lenBuf);
            }
            else
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(item.FilePath);
                BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)pathBytes.Length);
                ms.Write(lenBuf);
                ms.Write(pathBytes);
            }
        }
        return ms.ToArray();
    }

    internal static bool TryComputeStartupDelta(
        IReadOnlyList<StartupEntry> previous,
        IReadOnlyList<StartupEntry> current,
        out StartupInventoryDelta delta)
    {
        delta = new StartupInventoryDelta(0, 0, 0);
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] prevBytes = EncodeStartupDeltaRows(previous);
            byte[] currBytes = EncodeStartupDeltaRows(current);
            int verdict = spanky_startup_compute_delta(
                prevBytes,
                (nuint)prevBytes.Length,
                currBytes,
                (nuint)currBytes.Length,
                out StartupDeltaNative native);
            if (verdict != 1)
                return false;
            delta = new StartupInventoryDelta(native.Added, native.Removed, native.Changed);
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
