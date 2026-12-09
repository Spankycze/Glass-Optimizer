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
    internal readonly record struct RegistryValuesSnapshot(
        bool KeyPresent, IReadOnlyList<RegistryValueReading> Values);

    /// <summary>
    /// Reads the DWORD meaning out of a registry value object, whether it came
    /// from the native decoder or from <see cref="RegistryKey.GetValue"/>.
    /// Returns null when the stored type cannot carry a DWORD (REG_BINARY,
    /// REG_MULTI_SZ, out-of-range REG_QWORD, non-numeric REG_SZ), which lets the
    /// caller apply its own documented fallback instead of throwing and losing
    /// every remaining item in the batch. The native reader widens REG_WORD to
    /// <see cref="short"/> and REG_QWORD to <see cref="long"/>; REG_DWORD is
    /// signed <see cref="int"/>, so the unsigned wraps here exactly as the
    /// decoder's unchecked conversion does.
    /// </summary>
    internal static int? TryCoerceDword(object? raw)
    {
        switch (raw)
        {
            case null:
                return null;
            case int signed:
                return signed;
            case uint unsigned:
                return unchecked((int)unsigned);
            case long wide:
                return wide is >= int.MinValue and <= int.MaxValue ? (int)wide : null;
            case ulong wideUnsigned:
                return wideUnsigned <= int.MaxValue ? (int)wideUnsigned : null;
            case short word:
                return word;
            case ushort wordUnsigned:
                return wordUnsigned;
            case byte single:
                return single;
            case string text:
                string trimmed = text.Trim();
                if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    return parsed;
                if (uint.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsedUnsigned))
                    return unchecked((int)parsedUnsigned);
                return null;
            default:
                return null;
        }
    }

    /// Reads selected values through one native key open, preserving request
    /// order. A missing key yields confirmed absent values; a null answer means
    /// no verdict and leaves the caller's managed reader in charge.
    internal static RegistryValuesSnapshot? TryReadRegistryValues(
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

    // The indirect-string resolver arrived with ABI 0x000D3000; an older core has
    // no entry point to bind, so every caller keeps its own reading.
    private const uint ShellIndirectStringAbi = 0x000D3000;

    /// Expands one shell indirect string (`@{…?ms-resource://…}`,
    /// `@%SystemRoot%…`) into the text the shell would display.
    ///
    /// The deployment service caches a package display name in the registry, but
    /// for system apps it caches the indirect form and only the shell knows how
    /// to resolve it. One call answers what the projection pays by marshalling a
    /// package object and walking its resource map.
    ///
    /// A null answer means no verdict — the text is not in the indirect grammar,
    /// the shell refused it, or the core predates the export — and the caller
    /// keeps its own reading instead of displaying nothing.
    internal static string? TryResolveIndirectString(string? source)
    {
        if (!IsAvailable || Version < ShellIndirectStringAbi) return null;
        if (string.IsNullOrEmpty(source) || source[0] != '@') return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_resolve_indirect_string_utf8(source, buffer, capacity),
                    ref _indirectStringHint, 64 * 1024, out byte[] bytes))
                return null;

            return bytes.Length == 0 ? null : Encoding.UTF8.GetString(bytes);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }

    /// One scheduled task as the native walk reported it. `RawCommand` is still
    /// HTML-encoded and unexpanded, because that rule belongs to the caller.
}
