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

    internal static RegistryValuesSnapshot? TryReadRegistryValuesPhase(
        RegistryHive hive, RegistryView view, string subkey, IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < RegistryValuesAbi || string.IsNullOrWhiteSpace(subkey) ||
            subkey.Length > 32_767 || names is null || names.Count is < 1 or > 64 ||
            names.Any(name => string.IsNullOrEmpty(name) || name.Length > 16_383 ||
                              name.Any(char.IsControl)))
            return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_values_utf8(
                        nativeHive, nativeView, subkey, string.Join("\n", names), buffer, capacity),
                    ref _registryValuesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length < 1) return null;
            string[] header = lines[0].Split('\t');
            if (header.Length != 2 || !int.TryParse(header[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count != names.Count)
                return null;

            if (header[0] == "absent")
            {
                if (lines.Length != 1) return null;
                var absent = new RegistryValueReading[names.Count];
                Array.Fill(absent, new RegistryValueReading(false, 0, null));
                return new RegistryValuesSnapshot(false, absent);
            }
            if (header[0] != "present" || lines.Length != names.Count + 1) return null;

            var values = new RegistryValueReading[names.Count];
            for (int index = 0; index < values.Length; index++)
            {
                string line = lines[index + 1];
                if (line == "-")
                {
                    values[index] = new RegistryValueReading(false, 0, null);
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 2 || !int.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int kind) ||
                    !TryDecodeValue(kind, cells[1], out object? value))
                    return null;
                values[index] = new RegistryValueReading(true, kind, value);
            }
            return new RegistryValuesSnapshot(true, values);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }
}

