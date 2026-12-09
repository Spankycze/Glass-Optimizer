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
    internal readonly record struct TaskInventoryRow(
        string Path, bool Enabled, bool StartupTrigger, string? RawCommand);

    /// Reads the whole Task Scheduler tree in a single native pass.
    ///
    /// The managed walk resolved `Path`, `Enabled` and `Xml` through `dynamic`,
    /// so every property paid a DLR binder lookup plus an `IDispatch` name
    /// resolution on top of the COM call, and each task definition arrived as a
    /// managed string just to look for two trigger tags. The native walk keeps
    /// the XML inside the scheduler's own BSTR and drains each collection
    /// through one enumerator instead of an `Item` dispatch per entry.
    ///
    /// A false result means no verdict — including cancellation — and leaves the
    /// caller's own COM walk in charge, so nothing here can shorten the list a
    /// caller publishes.
    internal static bool TryReadTaskInventory(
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

    /// Reverses the native cell grammar: `-` absent, `~` present but empty, and
    /// `^^ ^I ^J ^M ^Z` for a caret, a tab, a newline, a carriage return and a
    /// NUL. A cell that keeps a leading `^` after that only carried a sigil.
    private static string? DecodeCell(string cell)
    {
        if (cell == "-") return null;
        if (cell == "~") return string.Empty;
        if (cell.StartsWith("^-", StringComparison.Ordinal) ||
            cell.StartsWith("^~", StringComparison.Ordinal))
            cell = cell[1..];
        if (cell.IndexOf('^') < 0) return cell;
        var sb = new StringBuilder(cell.Length);
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '^' && i + 1 < cell.Length && CellEscape(cell[i + 1]) is char mapped)
            {
                sb.Append(mapped);
                i++;
                continue;
            }
            // A caret before anything else is literal content, not an escape.
            sb.Append(cell[i]);
        }
        return sb.ToString();
    }

    private static char? CellEscape(char c) => c switch
    {
        '^' => '^',
        'I' => '\t',
        'J' => '\n',
        'M' => '\r',
        'Z' => '\0',
        _ => null,
    };

    /// Splits a `REG_MULTI_SZ` payload on the `^Z` joiner without confusing it
    /// with escaped content. A plain `Split` reads `^^` and the following
    /// character independently, so an element whose text really contains a caret
    /// before a capital Z encodes to `^^Z`, and `Split` cuts inside it: one value
    /// becomes two, `"^Z"` turns into `"^"` and `""`, and a comparison or a
    /// rollback then diffs data Windows never held. Because `^` always opens a
    /// two-character pair here, the pair is consumed as a unit and only the
    /// `^Z` pair itself separates cells.
    private static string[] SplitMultiCell(string cell)
    {
        if (cell.IndexOf('^') < 0) return new[] { cell };
        var parts = new List<string>();
        int start = 0;
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] != '^' || i + 1 >= cell.Length) continue;
            if (cell[i + 1] == 'Z')
            {
                parts.Add(cell[start..i]);
                i++;
                start = i + 1;
            }
            else
            {
                i++;
            }
        }
        parts.Add(cell[start..]);
        return parts.ToArray();
    }

}
