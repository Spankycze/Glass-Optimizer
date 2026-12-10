using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static IReadOnlyDictionary<string, string>? TryReadPowerShellModuleVersionsInvokePhase(string[] requested, string[] rootList, CancellationToken token)
    {
        static char[]? Pack(IReadOnlyList<string> values, int maxItemUnits)
        {
            int units = 0;
            foreach (string value in values)
            {
                if (string.IsNullOrEmpty(value) || value.Length > maxItemUnits)
                    return null;
                units += value.Length + 1;
            }
            if (units > 2 * 1024 * 1024) return null;

            var packed = new char[units];
            int offset = 0;
            foreach (string value in values)
            {
                value.CopyTo(0, packed, offset, value.Length);
                offset += value.Length + 1;
            }
            return packed;
        }

        try
        {
            char[]? packedNames = Pack(requested, 256);
            char[]? packedRoots = Pack(rootList, 32_767);
            if (packedNames == null || packedRoots == null) return null;
            var cancelBox = new int[1];
            CancellationTokenRegistration registration = default;
            GCHandle namesHandle = default;
            GCHandle rootsHandle = default;
            GCHandle cancelHandle = default;
            try
            {
                if (token.CanBeCanceled)
                    registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                namesHandle = GCHandle.Alloc(packedNames, GCHandleType.Pinned);
                rootsHandle = GCHandle.Alloc(packedRoots, GCHandleType.Pinned);
                cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);

                if (!TryReadUtf8Snapshot(
                        (buffer, capacity) => spanky_resolve_powershell_modules_utf8(
                            namesHandle.AddrOfPinnedObject(), packedNames.Length, requested.Length,
                            rootsHandle.AddrOfPinnedObject(), packedRoots.Length, rootList.Length,
                            cancelHandle.AddrOfPinnedObject(), buffer, capacity),
                        ref _powerShellModuleVersionsHint, 1024 * 1024, out byte[] bytes))
                    return null;

                token.ThrowIfCancellationRequested();
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0 || !text.EndsWith('\n')) return null;
                string[] lines = text[..^1].Split('\n');
                if (lines.Length != requested.Length) return null;

                var remaining = new HashSet<string>(requested, StringComparer.Ordinal);
                if (remaining.Count != requested.Length) return null;
                var result = new Dictionary<string, string>(requested.Length, StringComparer.Ordinal);
                foreach (string line in lines)
                {
                    string[] cells = line.Split('\t');
                    if (cells.Length != 2) return null;
                    string? name = DecodeCell(cells[0]);
                    if (string.IsNullOrEmpty(name) || !remaining.Remove(name)) return null;
                    string version = cells[1] == "-" ? "Missing" : cells[1];
                    if (version != "Missing" &&
                        (!System.Version.TryParse(version, out System.Version? parsed) ||
                         parsed.ToString() != version))
                        return null;
                    if (!result.TryAdd(name, version)) return null;
                }
                return result.Count == requested.Length ? result : null;
            }
            finally
            {
                if (cancelHandle.IsAllocated) cancelHandle.Free();
                if (rootsHandle.IsAllocated) rootsHandle.Free();
                if (namesHandle.IsAllocated) namesHandle.Free();
                registration.Dispose();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }
}

