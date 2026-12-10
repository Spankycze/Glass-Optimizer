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

    internal static bool TrySweepTempFilesPhase(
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
}

