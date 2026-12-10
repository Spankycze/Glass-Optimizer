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

    internal static bool TryReadTaskInventoryPhase(
        bool enrich, CancellationToken token, out TaskInventoryRow[] rows)
    {
        rows = Array.Empty<TaskInventoryRow>();
        if (!IsAvailable) return false;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_task_inventory_utf8(
                        enrich ? 1 : 0, cancelAddress, buffer, capacity),
                    ref _taskInventoryHint, 2 * 1024 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return false;
            string[] lines = text.Split('\n');
            if (lines[^1].Length != 0) return false;
            var parsed = new List<TaskInventoryRow>(lines.Length - 1);
            for (int index = 0; index < lines.Length - 1; index++)
            {
                string[] cells = lines[index].Split('\t');
                if (cells.Length != 4) return false;
                if (cells[1].Length != 1 || cells[2].Length != 1) return false;
                if (cells[1][0] != '0' && cells[1][0] != '1') return false;
                if (cells[2][0] != '0' && cells[2][0] != '1') return false;
                string? path = DecodeCell(cells[0]);
                // An empty path is not a task the caller can key on, so the
                // whole answer is refused rather than dropping a row.
                if (string.IsNullOrEmpty(path)) return false;
                string? command = DecodeCell(cells[3]);
                parsed.Add(new TaskInventoryRow(
                    path!, cells[1][0] == '1', cells[2][0] == '1',
                    string.IsNullOrEmpty(command) ? null : command));
            }
            rows = parsed.ToArray();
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
}

