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

    internal static bool TryGetDirectoryUsagePhase(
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
}

