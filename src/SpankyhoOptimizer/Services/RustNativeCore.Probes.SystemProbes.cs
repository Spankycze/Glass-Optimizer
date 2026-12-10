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

    internal static IReadOnlyList<(Guid Guid, bool Active, string Name)>? TryGetPowerSchemeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_power_scheme_snapshot_utf8, ref _powerSchemeSnapshotHint,
                    4 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n')) return null;
            var result = new List<(Guid, bool, string)>();
            var seen = new HashSet<Guid>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length != 3 || !Guid.TryParseExact(fields[0], "D", out Guid guid) ||
                    (fields[1] != "0" && fields[1] != "1") || guid == Guid.Empty ||
                    fields[2].Contains('\r') || fields[2].Contains('\n') || !seen.Add(guid))
                    return null;
                result.Add((guid, fields[1] == "1", fields[2]));
            }
            if (result.Count == 0 || result.Count(static x => x.Item2) != 1) return null;
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadServiceRegistryString(RegistryKey key, string valueName, out string value)
    {
        value = string.Empty;
        if (!IsAvailable || key is null) return false;
        try
        {
            var buffer = new char[32768];
            if (spanky_try_read_service_registry_string(key.Handle, valueName, buffer, (uint)buffer.Length) == 0) return false;
            int end = Array.IndexOf(buffer, '\0');
            if (end < 0) return false;
            value = new string(buffer, 0, end);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadDriverRegistryType(RegistryKey key, out int type) =>
        TryReadDriverRegistryDword(key, "Type", out type);

    internal static bool TryReadDriverRegistryDword(RegistryKey key, string valueName, out int value)
    {
        value = 0;
        if (!IsAvailable || key is null) return false;
        try { return spanky_try_read_driver_registry_dword(key.Handle, valueName, out value) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static (string Product, string Build, string Display, string Ubr, string Cpu)? TryGetSystemIdentity()
    {
        if (!IsAvailable) return null;
        try
        {
            int sizeResult = spanky_get_system_identity_utf8(0, 0);
            if (sizeResult >= 0 || sizeResult == int.MinValue || sizeResult < -64 * 1024) return null;
            int required = -sizeResult;
            nint buffer = Marshal.AllocHGlobal(required);
            try
            {
                int written = spanky_get_system_identity_utf8(buffer, (uint)required);
                if (written < 0 || written >= required) return null;
                byte[] bytes = new byte[written];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                string? text = new UTF8Encoding(false, true).GetString(bytes);
                string[] fields = text.Split('\t');
                if (fields.Length != 5 || fields.Any(string.IsNullOrWhiteSpace) ||
                    fields.Any(field => field.AsSpan().IndexOfAny(SystemIdentitySeparators) >= 0)) return null;
                return (fields[0], fields[1], fields[2], fields[3], fields[4]);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadCurrentProcessCpuTime(out TimeSpan cpu)
    {
        cpu = default;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_current_process_cpu_ticks(out long ticks) == 0) return false;
            cpu = TimeSpan.FromTicks(ticks);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadCurrentProcessHandleCount(out int count)
    {
        count = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_handle_count(out count) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }


}
