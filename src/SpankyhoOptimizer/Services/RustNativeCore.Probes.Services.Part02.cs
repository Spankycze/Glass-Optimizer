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
    internal static IReadOnlyList<ContextMenuHandlerRow>? TryGetContextMenuHandlers()
    {
        if (!IsAvailable || Version < ContextMenuHandlersAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_context_menu_handlers_utf8,
                    ref _contextMenuHandlersHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<ContextMenuHandlerRow>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var rows = new List<ContextMenuHandlerRow>(lines.Length);
            foreach (string line in lines)
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 4 ||
                    !int.TryParse(cells[2], System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out int location) ||
                    location is < 0 or > 2 || cells[3] is not ("0" or "1"))
                    return null;
                string? name = DecodeCell(cells[0]);
                string? clsid = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(name) || name.Length > 16_384 ||
                    name.Contains('\\') || name.Contains('\0') ||
                    string.IsNullOrEmpty(clsid) || !clsid.StartsWith('{'))
                    return null;
                rows.Add(new ContextMenuHandlerRow(name, clsid, location, cells[3] == "0"));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyDictionary<string, string>? TryReadPowerShellModuleVersions(
        IReadOnlyList<string> names, IReadOnlyList<string> roots, CancellationToken token)
    {
        if (!IsAvailable || Version < PowerShellModulesAbi || names == null || roots == null ||
            names.Count == 0 || names.Count > 64 || roots.Count == 0 || roots.Count > 64)
            return null;

        token.ThrowIfCancellationRequested();
        string[] requested = names.ToArray();
        string[] rootList = roots.ToArray();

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

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_service_status_snapshot_utf8,
                    ref _serviceStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(bytes.Length / 24, StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('	');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) || state is < 1 or > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                        return null;
                    if (!result.TryAdd(line[..separator], (ServiceControllerStatus)state)) return null;
                }
                return result.Count == 0 ? null : result;
            }
        }
        // Only a missing or unreadable binary retires the native core; a bad
        // payload from one call is a no-verdict for that call alone.
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal static IReadOnlyList<ServiceControllerStatus>? TryGetServiceDependentsStatus(string serviceName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(serviceName) ||
            serviceName.Length > 256 || serviceName.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
            return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_service_dependents_status_utf8(serviceName,buffer, capacity),
                    ref _serviceDependentsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0) return Array.Empty<ServiceControllerStatus>();
                if (!text.EndsWith('\n')) return null;

                var result = new List<ServiceControllerStatus>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] lines = text.Split('\n');
                for (int index = 0; index < lines.Length; index++)
                {
                    string line = lines[index];
                    if (line.Length == 0 && index == lines.Length - 1) continue; // final newline
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || separator == line.Length - 1 ||
                        string.IsNullOrWhiteSpace(line[..separator]) ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 ||
                        !seen.Add(line[..separator]) ||
                        !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) || state is < 1 or > 7)
                        return null;
                    result.Add((ServiceControllerStatus)state);
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetDriverStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_driver_status_snapshot_utf8,
                    ref _driverStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) || state is < 1 or > 7 ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 || !result.TryAdd(line[..separator], (ServiceControllerStatus)state))
                        return null;
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }
}
