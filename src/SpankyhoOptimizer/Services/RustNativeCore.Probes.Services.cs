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

    public static bool TryQueryServiceStartType(string name, out uint startType, out int error)
    {
        startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_start_type(name, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryQueryServiceConfig(string name, out uint serviceType, out uint startType, out int error)
    {
        serviceType = 0; startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_config(name, out serviceType, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySetIntelBluetoothDeviceState(string instanceId, bool enable, out int error)
    {
        error = 0;
        if (!IsAllowedIntelBluetoothInstanceId(instanceId) || !IsAvailable) return false;
        try
        {
            int result = spanky_set_intel_bluetooth_device_state(instanceId, enable ? 1u : 0u);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static bool IsAllowedIntelBluetoothInstanceId(string? instanceId)
    {
        const string prefix = @"USB\VID_8087&PID_";
        if (instanceId is not { Length: > 27 and < 256 } ||
            !instanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            instanceId.Any(char.IsControl) || instanceId.Contains('"')) return false;
        int pidStart = prefix.Length;
        if (instanceId.Length <= pidStart + 5 || instanceId[pidStart + 4] != '\\') return false;
        for (int i = pidStart; i < pidStart + 4; i++)
            if (!Uri.IsHexDigit(instanceId[i])) return false;
        return true;
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatuses(
        IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < ServiceStatusBatchAbi || names == null) return null;
        string[] requested = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (requested.Length == 0)
            return new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
        if (requested.Length > 256) return null;

        int units = 0;
        foreach (string name in requested)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
                name.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
                return null;
            units += name.Length + 1;
        }
        if (units > 1024 * 1024) return null;

        var packed = new char[units];
        int offset = 0;
        foreach (string name in requested)
        {
            name.CopyTo(0, packed, offset, name.Length);
            offset += name.Length + 1;
        }

        GCHandle listHandle = GCHandle.Alloc(packed, GCHandleType.Pinned);
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_query_service_statuses_utf8(
                        listHandle.AddrOfPinnedObject(), units, requested.Length, buffer, capacity),
                    ref _serviceStatusQueryHint, 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var remaining = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, ServiceControllerStatus>(
                requested.Length, StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                int separator = line.LastIndexOf('\t');
                if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) ||
                    state > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                    return null;
                string name = line[..separator];
                if (!remaining.Remove(name)) return null;
                if (state != 0)
                    result.Add(name, (ServiceControllerStatus)state);
            }
            return remaining.Count == 0 ? result : null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
        finally { listHandle.Free(); }
    }

    internal readonly record struct ShellHandlerRow(string Clsid, string? Path);

    internal static IReadOnlyList<ShellHandlerRow>? TryGetShellHandlerRows()
    {
        if (!IsAvailable || Version < ShellHandlerRowsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_shell_handler_rows_utf8,
                    ref _shellHandlerRowsHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            string[] lines = text.Split('\n');
            var rows = new List<ShellHandlerRow>(lines.Length);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 2) return null;
                string? clsid = DecodeCell(cells[0]);
                string? path = DecodeCell(cells[1]);
                if (string.IsNullOrWhiteSpace(clsid)) return null;
                rows.Add(new ShellHandlerRow(clsid, path));
                if (rows.Count > 4096) return null;
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal readonly record struct ContextMenuHandlerRow(
        string Name, string Clsid, int Location, bool Enabled);


}
