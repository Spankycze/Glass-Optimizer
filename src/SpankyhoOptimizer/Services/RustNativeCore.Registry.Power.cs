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
    internal readonly record struct PowerAliasRow(string Symbol, string Identifier);

    // `powercfg /aliases` costs a child process and prints text whose layout a
    // locale change owns, while the map it returns decides whether a power read
    // or write stays native at all. The symbols exist in no registry key, so the
    // table is compiled into the tool; the same 33 rows are answered from a
    // static table here, and a row that does not parse yields null so the caller
    // keeps reading the tool rather than resolving against a partial map.
    private const uint PowerAliasAbi = 0x000D3300;

    internal static IReadOnlyList<PowerAliasRow>? TryGetPowerAliasRows()
    {
        if (!IsAvailable || Version < PowerAliasAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_power_alias_rows_utf8(buffer, capacity),
                    ref _powerAliasRowsHint, 64 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var rows = new List<PowerAliasRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 2) return null;
                if (cells[0].Length == 0 || !Guid.TryParse(cells[1], out _)) return null;
                rows.Add(new PowerAliasRow(cells[0], cells[1]));
            }
            if (rows.Count == 0) return null;
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // A resolver table is read out of a document downloaded from the network,
    // so the scan over text whose shape is not ours answers here. An argument
    // the row format cannot carry - a tab or a newline inside a quoted name -
    // yields null and the service parses the document itself, which is also
    // what happens on a core without the export.
    private const uint DnsUpstreamAbi = 0x000D3A00;

    internal readonly record struct DnsUpstreamRow(
        string Protocol,
        string Address,
        int Port,
        string TlsHost,
        string Provider);

    internal static IReadOnlyList<DnsUpstreamRow>? TryParseDnsUpstream(string source)
    {
        if (!IsAvailable || Version < DnsUpstreamAbi || source.Length == 0) return null;
        byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
        if (sourceBytes.Length == 0 || sourceBytes.Length > 8 * 1024 * 1024) return null;
        nint input = Marshal.AllocHGlobal(sourceBytes.Length);
        try
        {
            Marshal.Copy(sourceBytes, 0, input, sourceBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_parse_dns_upstream_utf8(
                    buffer, capacity, input, (nuint)sourceBytes.Length),
                    ref _dnsUpstreamRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // An empty table is a verdict: the document simply held no call
            // site. Anything that stops short of a whole row is not a table.
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            var rows = new List<DnsUpstreamRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 5) return null;
                if (!int.TryParse(cells[2],
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int port))
                    return null;
                if (cells[0].Length == 0 || cells[1].Length == 0 || cells[4].Length == 0) return null;
                rows.Add(new DnsUpstreamRow(cells[0], cells[1], port, cells[3], cells[4]));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(input); }
    }

    // The three wording exports that answer from the row they already format - a
    // power-setting label, an interrupt affinity policy and the interrupt-device
    // group - arrived in one core, so they share a single floor. An identifier the
    // native table does not know is no verdict rather than a guess about how a
    // later setting would want to read.
    private const uint LabelFormatAbi = 0x000D3500;

    internal static bool TryFormatPowerValue(string id, int? value, out string label)
    {
        label = string.Empty;
        if (!IsAvailable || string.IsNullOrEmpty(id) || Version < LabelFormatAbi) return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_power_value_utf8(
                        id, value ?? 0, value is null ? 0 : 1, buffer, capacity),
                    ref _powerLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The affinity policy of an interrupt device names itself the same way, from
    // one number, and the row that shows it already read that number.
    internal static bool TryFormatInterruptPolicy(int? policy, out string label)
    {
        label = string.Empty;
        if (!IsAvailable || Version < LabelFormatAbi) return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_interrupt_policy_utf8(
                        policy ?? 0, policy is null ? 0 : 1, buffer, capacity),
                    ref _interruptPolicyLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Only devices whose affinity is worth reading appear in the interrupt list,
    // and the rule compares the class and description the inventory already
    // returned. An empty category is the verdict "this device is not in the
    // list", which is not the same as no verdict at all.
    internal static bool TryClassifyInterruptDevice(
        string? deviceClass, string? friendlyName, out string category)
    {
        category = string.Empty;
        // The ABI hands the kernel a NUL-terminated string, so text carrying a
        // NUL would be read as ending there - shorter than the managed rule
        // compares. No verdict keeps the whole text in front of the rule.
        if (!IsAvailable || Version < LabelFormatAbi ||
            (deviceClass?.Contains('\0') ?? false) || (friendlyName?.Contains('\0') ?? false))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_classify_interrupt_device_utf8(
                        deviceClass, friendlyName, buffer, capacity),
                    ref _interruptDeviceGroupHint, 256, out byte[] bytes))
                return false;
            category = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The rule these read is a constant; only the text it is asked of arrives at
    // run time, and the text is already in the caller's hand. The native answer
    // is therefore either exactly what the managed pattern would have said or no
    // answer at all, which happens when a character class or a line terminator
    // could be read differently by the two engines - then the caller keeps its
    // own pattern and the verdict stays written where it is used.
}
