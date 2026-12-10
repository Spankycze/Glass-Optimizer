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

    internal static bool TryGetInstalledAppRowsPhase(
        bool includeDetails, CancellationToken token, out InstalledAppRow[] rows)
    {
        rows = Array.Empty<InstalledAppRow>();
        if (!IsAvailable || Version < InstalledAppInventoryAbi) return false;
        token.ThrowIfCancellationRequested();

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_installed_app_rows_utf8(
                        includeDetails ? 1 : 0, cancelAddress, buffer, capacity),
                    ref _installedAppRowsHint, 8 * 1024 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length == 0) return true;
            if (!text.EndsWith('\n')) return false;
            string[] lines = text.Split('\n');
            if (lines[^1].Length != 0 || lines.Length - 1 > 4096) return false;
            var parsed = new List<InstalledAppRow>(lines.Length - 1);
            for (int index = 0; index < lines.Length - 1; index++)
            {
                string[] cells = lines[index].Split('\t');
                if (cells.Length != 8) return false;
                string? name = DecodeCell(cells[0]);
                string? fullName = DecodeCell(cells[1]);
                string? familyName = DecodeCell(cells[2]);
                string? displayName = DecodeCell(cells[3]);
                string? publisherDisplayName = DecodeCell(cells[4]);
                string? publisherId = DecodeCell(cells[5]);
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(fullName) ||
                    familyName is null || displayName is null ||
                    publisherDisplayName is null || publisherId is null)
                    return false;
                string? root = DecodeCell(cells[6]);
                string? logo = DecodeCell(cells[7]);
                parsed.Add(new InstalledAppRow(
                    name, fullName, familyName, displayName, publisherDisplayName, publisherId,
                    string.IsNullOrEmpty(root) ? null : root,
                    string.IsNullOrEmpty(logo) ? null : logo));
            }
            rows = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }
}

