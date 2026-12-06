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

    internal readonly record struct InstalledAppRow(
        string Name,
        string FullName,
        string FamilyName,
        string DisplayName,
        string PublisherDisplayName,
        string PublisherId,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal readonly record struct InstalledPackageRow(
        string Name,
        bool IsFramework,
        bool IsResourcePackage,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal static bool TryGetInstalledAppRows(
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

    internal static bool TryFindInstalledPackage(
        string fullName, bool allUsers, bool includeDetails, out InstalledPackageRow? package)
    {
        package = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(fullName) || fullName.Length > 32_767 ||
            fullName.IndexOf('\0') >= 0)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_find_installed_package_utf8(
                        fullName, allUsers ? 1 : 0, includeDetails ? 1 : 0, buffer, capacity),
                    ref _installedPackageHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 5 || cells[1].Length != 1 || cells[2].Length != 1 ||
                (cells[1][0] != '0' && cells[1][0] != '1') ||
                (cells[2][0] != '0' && cells[2][0] != '1'))
                return false;
            string? name = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(name)) return false;
            string? root = DecodeCell(cells[3]);
            string? logo = DecodeCell(cells[4]);
            package = new InstalledPackageRow(
                name, cells[1][0] == '1', cells[2][0] == '1',
                string.IsNullOrEmpty(root) ? null : root,
                string.IsNullOrEmpty(logo) ? null : logo);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryResolveInstalledAppLogo(
        string? root, string? relative, out string? path)
    {
        path = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767 ||
            (relative?.Length ?? 0) > 32_767 || root.IndexOf('\0') >= 0 ||
            (relative is not null && relative.IndexOf('\0') >= 0))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_resolve_installed_app_logo_utf8(
                        root, relative ?? string.Empty, buffer, capacity),
                    ref _installedAppLogoHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 1) return false;
            string? resolved = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(resolved)) return false;
            path = resolved;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    /// Turns one encoded data cell back into the managed value shape. Integer
    /// kinds arrive as decimal text; an `x`-prefixed cell there means the stored
    /// byte count did not match the declared type, which has no faithful managed
    /// equivalent and therefore refuses an answer instead of zero-padding.
    private static bool TryDecodeValue(int kind, string cell, out object? value)
    {
        value = null;
        switch (kind)
        {
            case 1:
            case 2:
                value = DecodeCell(cell) ?? string.Empty;
                return true;
            // SYMBOLIC_LINK_VALUE nese cíl odkazu, ale RegistryKey.GetValue ho
            // vrací jako null, tedy žádnou hodnotu. Hex text by se tvářil jako
            // načtený obsah a srovnání nebo rollback by počítal s daty, která
            // .NET nikdy nedá.
            case 6:
                return true;
            case 7:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<string>(); return true; }
                string[] parts = SplitMultiCell(cell);
                var texts = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    texts[i] = DecodeCell(parts[i]) ?? string.Empty;
                value = texts;
                return true;
            // An `x` cell under an integer kind means the stored byte count
            // contradicted the declared type, so refuse instead of padding.
            // The core writes the raw unsigned bit pattern, while the managed
            // reader hands a DWORD back as Int32, so a value at or above 2^31
            // - such as the 0xFFFFFFFF a flag or a color often stores - has to
            // arrive through the unsigned parse and wrap like the runtime does.
            // Parsing it signed would refuse the whole key instead.
            case 4:
                if (!uint.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out uint dword))
                    return false;
                value = unchecked((int)dword);
                return true;
            case 11:
                if (!ulong.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong qword))
                    return false;
                value = unchecked((long)qword);
                return true;
            default:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<byte>(); return true; }
                if (cell.Length > 1 && cell[0] == 'x' &&
                    TryHexBytes(cell[1..], out byte[] raw))
                {
                    value = raw;
                    return true;
                }
                value = DecodeCell(cell);
                return value is not null;
        }
    }

    private static bool TryHexBytes(string text, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (text.Length % 2 != 0) return false;
        var result = new byte[text.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            int high = HexDigit(text[i * 2]);
            int low = HexDigit(text[i * 2 + 1]);
            if (high < 0 || low < 0) return false;
            result[i] = (byte)((high << 4) | low);
        }
        bytes = result;
        return true;
    }

    private static int HexDigit(char c) =>
        c is >= '0' and <= '9' ? c - '0'
        : c is >= 'a' and <= 'f' ? c - 'a' + 10
        : c is >= 'A' and <= 'F' ? c - 'A' + 10
        : -1;

    /// Company, product and file version of one executable, read natively.
    ///
    /// The managed reader walks the same version resource but marshals every
    /// string separately; one call returns the three the UI actually shows. A
    /// null field means the resource has no such string, which the managed
    /// reader also reports as null, so callers keep their own wording. A false
    /// answer means no verdict, so the caller keeps its own reader.
    internal readonly record struct NativeVersionInfo(
        string? CompanyName, string? ProductVersion, string? FileVersion);

    internal static bool TryGetVersionInfo(string path, out NativeVersionInfo info)
    {
        info = default;
        if (!IsAvailable || string.IsNullOrWhiteSpace(path) || path.Length > 32_767)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_version_info_utf8(path, buffer, capacity),
                    ref _versionInfoHint, 8 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 3) return false;
            string? company = DecodeCell(cells[0]);
            string? product = DecodeCell(cells[1]);
            string? file = DecodeCell(cells[2]);
            info = new NativeVersionInfo(company, product, file);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
    }

    // Both row classifiers - the driver group the kernel already had the class and
    // description for, and the Debloater group of a package name - shipped in the
    // same core, so one floor covers them and a retirement removes both at once.
    // The row width is part of the contract: a kernel that predates the columns
    // yields no inventory rather than an ungrouped one.
    private const uint RowCategoryAbi = 0x000D3400;
    private const uint PresentDeviceCandidateAbi = 0x000D6300;
    private const uint UsbHidPowerAbi = 0x000D6F00;
    private const uint InventoryHealthCountsAbi = 0x000D7200;
    private const uint WindowsUpdateErrorsAbi = 0x000D7300;

    // The full walk now takes the cancel flag as its first argument. A kernel
    // that predates it must answer no verdict rather than be called with an
    // argument it would read as the buffer.
    private const uint DriverInventoryCancelAbi = 0x000D3900;

    private static IReadOnlyList<(string, string, string, string, string, string, long, string, bool, int, string)>
        ParseDriverInventoryRows(Func<nint, nuint, nint> read, ref int hintBytes,
            CancellationToken token, bool useInstanceIdForMissingName = true)    {
        if (!TryReadUtf8Snapshot(read, ref hintBytes, 32 * 1024 * 1024, out byte[] bytes))
            return null;
        var result = new List<(string, string, string, string, string, string, long, string, bool, int, string)>();
        foreach (string rawLine in Encoding.UTF8.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            token.ThrowIfCancellationRequested();
            string[] fields = rawLine.TrimEnd('\r').Split('\t');
            if (fields.Length != 11 || string.IsNullOrWhiteSpace(fields[0]) ||
                !long.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out long dateFileTime) || dateFileTime < 0 ||
                (fields[8] != "0" && fields[8] != "1") ||
                !int.TryParse(fields[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out int errorCode) || fields[10].Length == 0)
                return null;
            result.Add((fields[0],
                fields[2].Length == 0 && useInstanceIdForMissingName ? fields[0] : fields[2],
                fields[1], string.IsNullOrWhiteSpace(fields[3]) ? "Unknown" : fields[3],
                fields[4], fields[5], dateFileTime, fields[7], fields[8] == "1", errorCode,
                fields[10]));
        }
        return result;
    }

    internal static IReadOnlyList<(bool Present, int ProblemCode)>? TryGetPnpCoverage(
        CancellationToken token = default)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_pnp_coverage_utf8(buffer, capacity),
                    ref _pnpCoverageHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(bool, int)>(256);
                foreach (string line in Encoding.UTF8.GetString(bytes)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    token.ThrowIfCancellationRequested();
                    string[] fields = line.Split('\t');
                    if (fields.Length != 3 || fields[0].Length == 0 ||
                        !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int problem) ||
                        (fields[1] != "0" && fields[1] != "1")) return null;
                    result.Add((fields[1] == "1", problem));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    /// One `powercfg` alias and the GUID it names.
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
    private const uint ToolOutputVerdictAbi = 0x000D3600;

    private static int _googleDriveIdsHint = 4 * 1024;
    private static int _cpuArchitectureHint = 64;

    // `bcdedit /enum {current}` was the last primary read that started a process,
    // and what its callers ask of it is whether one named setting is there. The
    // rows are the store's own element values under a table limited to the ids
    // whose spelling the tool was seen to produce, so a row here is a line the
    // tool would have printed: separated by a tab, which every whitespace class
    // below already treats as a separator, and complete or absent. A `{current}`
    // that cannot be resolved uniquely, an enumeration that stops short or a
    // payload that contradicts its element id yields null and the caller runs the
    // tool, which is also what happens on a core without this export.
    private const uint BcdStoreAbi = 0x000D4300;

    private static int _bcdCurrentRowsHint = 4 * 1024;

    internal static string? TryGetBcdCurrentRows()
    {
        if (!IsAvailable || Version < BcdStoreAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_bcd_current_rows_utf8(buffer, capacity),
                    ref _bcdCurrentRowsHint, 64 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // The core only ever answers with whole rows, so a payload that does
            // not end its last row is not an answer this reader can trust.
            if (bytes.Length != 0 && !text.EndsWith('\n')) return null;
            return text;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadBcdHypervisorOff(string? text, out bool off)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_hypervisor_off, out off);

    internal static bool TryReadBcdTimerOverride(string? text, out bool overridden)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_timer_override, out overridden);

    internal static bool TryReadIpv6TransitionDisabled(string? text, out bool disabled)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_ipv6_transition_disabled, out disabled);

    private static bool ReadToolVerdict(
        uint requiredVersion, string? text, Func<string, int> ask, out bool answer)
    {
        answer = false;
        if (!IsAvailable || Version < requiredVersion || text is null || text.Contains('\0'))
            return false;
        try
        {
            int verdict = ask(text);
            if (verdict < 0) return false;
            answer = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A privileged launch contract decides whether an elevated process may be
    // started at all, so a core that is certain about a rejection answers with
    // it; text whose control characters or case model the two engines could
    // read differently is no verdict and the managed rules decide, as before.
    private const uint PrivilegedGateAbi = 0x000D3B00;

    internal static bool TryReadPrivilegedExecutableAllowed(string? file, out bool allowed)
        => ReadToolVerdict(PrivilegedGateAbi, file, spanky_privileged_executable_allowed, out allowed);

    internal static bool TryReadPrivilegedArgumentsAllowed(
        string? executable,
        string? arguments,
        out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < PrivilegedGateAbi
            || executable is null || arguments is null
            || executable.Contains('\0') || arguments.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_privileged_arguments_allowed(executable, arguments);
            if (verdict < 0) return false;
            allowed = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The Default Guard table decides whether a documented registry override is
    // bad enough to revert, whether reverting deletes the value, and whether the
    // group needs an administrator. Each answer gates a machine registry write
    // or an elevated repair request, so the core answers when it is certain and
    // declines a rule name it does not carry or a number that is not the
    // canonical decimal a REG_DWORD is rendered as; the managed rule decides
    // those, exactly as it did before the table moved.
    private const uint DefaultGuardAbi = 0x000D3C00;

    internal static bool TryReadDefaultGuardRestoresByRemoving(string? name, out bool removes)
        => ReadToolVerdict(DefaultGuardAbi, name, spanky_default_guard_restores_by_removing, out removes);

    internal static bool TryReadDefaultGuardNeedsAdministrator(string? group, out bool elevated)
        => ReadToolVerdict(DefaultGuardAbi, group, spanky_default_guard_needs_administrator, out elevated);

    internal static bool TryReadDefaultGuardExpectedKind(string? name, out int kind)
    {
        kind = -1;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0'))
            return false;
        try
        {
            int answer = spanky_default_guard_expected_kind(name);
            if (answer < 0) return false;
            kind = answer;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A null `value` here is a real observation - the guarded value is absent -
    // so it is marshalled as a null pointer rather than filtered out.
    internal static bool TryReadDefaultGuardShouldRestore(
        string? name,
        int kind,
        string? value,
        out bool restore)
    {
        restore = false;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0')
            || (value is not null && value.Contains('\0')))
            return false;
        try
        {
            int verdict = spanky_default_guard_should_restore(name, kind, value);
            if (verdict < 0) return false;
            restore = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Which worker action needs an elevated process, which one the host
    // dispatches at all, and which service identity the AI resource manager
    // must never touch: three lists whose answer decides a privilege or blocks
    // a machine mutation. The core answers a name it can read as ASCII, where
    // ignoring case is arithmetic and cannot differ between the engines;
    // anything else, and any name holding a NUL that a C string cannot carry,
    // is decided by the managed lists as before. Adding an action to a table
    // changes an answer, not just a signature, so the gate sits at the version
    // that admitted it: an older core says "not privileged, not handled" and
    // would start the mutation in the controller instead of the worker.
    private const uint WorkerActionTablesAbi = 0x000D8200;

    internal static bool TryReadWorkerActionRequiresElevation(string? action, out bool elevated)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_requires_elevation, out elevated);

    internal static bool TryReadWorkerActionIsHandled(string? action, out bool handled)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_is_handled, out handled);

    internal static bool TryReadAiServiceIsCritical(string? name, out bool critical)
        => ReadToolVerdict(WorkerActionTablesAbi, name, spanky_ai_service_is_critical, out critical);

    // Six guard rules over text the caller already holds: which archive member
    // may be extracted and which entry type may reach the file system, which
    // service name may get a receipt, which task folder the scheduler may be
    // pointed at, and what origin an installer and an upstream snapshot may
    // come from. Unlike the list membership above, no rule on the path that
    // accepts reads a case table or a Unicode category, so the core answers the
    // whole text; only the archive rule compares ignore-case, and it answers
    // just ASCII plus the three superscript digits the rule itself names. A NUL,
    // which a C string cannot carry, and text the reader cannot take in whole
    // stay with the managed rule.
    private const uint TextGuardRulesAbi = 0x000D3E00;
    private const uint ExtractedArchiveTreeAbi = 0x000D7400;

    internal static bool TryValidateExtractedArchiveTree(string root, out int verdict)
    {
        verdict = -1;
        if (!IsAvailable || Version < ExtractedArchiveTreeAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;
        try
        {
            verdict = spanky_validate_extracted_archive_tree(root);
            return verdict is >= 0 and <= 5;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadArchiveEntryPartsAreSafe(string? entry, out bool safe)
        => ReadToolVerdict(TextGuardRulesAbi, entry, spanky_archive_entry_parts_are_safe, out safe);

    internal static bool TryReadArchiveListingIsPlain(string? listing, out bool plain)
        => ReadToolVerdict(TextGuardRulesAbi, listing, spanky_archive_listing_types_are_plain, out plain);

    internal static bool TryReadServiceStartNameIsValid(string? name, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, name, spanky_service_start_name_is_valid, out valid);

    internal static bool TryReadTaskPathIsValid(string? path, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, path, spanky_task_path_is_valid, out valid);

    internal static bool TryReadInstallerUrlIsOfficial(string? url, out bool official)
        => ReadToolVerdict(TextGuardRulesAbi, url, spanky_release_installer_url_is_official, out official);

    internal static bool TryReadGitCommitIsCanonical(string? commit, out bool canonical)
        => ReadToolVerdict(TextGuardRulesAbi, commit, spanky_git_commit_is_canonical, out canonical);

    // Three name tables stand in front of a delete: the caches the temporary
    // sweep must never remove, the components the running build has retired and
    // the two directory names the startup cleanup may read as its own. Membership
    // is a per-unit ignore-case compare, and above U+007F the managed comparison
    // and the core's single-unit fold are not the same rule - a long s and a
    // dotless i are the measured examples - so the core declines any name holding
    // such a unit and the managed table decides it. Because every entry is ASCII
    // and no non-ASCII unit folds onto an ASCII one, the decline never withholds a
    // match; the probe sweeps the units these tables actually use to show that.
    private const uint ProtectedNamesAbi = 0x000D3F00;

    internal static bool TryReadTempCacheDirectoryIsProtected(string? name, out bool isProtected)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_temp_cache_directory_is_protected, out isProtected);

    internal static bool TryReadServiceComponentIsRetired(string? name, out bool retired)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_service_component_is_retired, out retired);

    internal static bool TryReadLegacyRootNameIsRecognized(string? name, out bool recognized)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_legacy_root_name_is_recognized, out recognized);

    // Three tier tables stand in front of a switch-off: the task path prefixes
    // that must stay enabled, the service names that are critical or tied to a
    // feature, and the sections the automatic tuner may only read. The core
    // answers these instead of declining non-ASCII text because every entry is
    // ASCII and no managed ignore-case comparer folds a unit at or above U+0080
    // onto an ASCII one - so above that limit both engines find no match, and
    // the probe sweeps the units of these tables to show it. The Czech reason
    // that goes with a tier stays with the caller.
    private const uint SafetyTiersAbi = 0x000D4000;

    internal static bool TryReadTaskPathSafetyLevel(string? path, out int level)
        => ReadToolTier(SafetyTiersAbi, path, spanky_task_path_safety_level, out level);

    internal static bool TryReadServiceNameSafetyLevel(string? name, out int level)
        => ReadToolTier(SafetyTiersAbi, name, spanky_service_name_safety_level, out level);

    internal static bool TryReadAiTweakSectionIsManual(string? section, string? group, out bool manual)
    {
        manual = false;
        if (!IsAvailable || Version < SafetyTiersAbi
            || section is null || group is null
            || section.Contains('\0') || group.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_ai_tweak_section_is_manual(section, group);
            if (verdict < 0) return false;
            manual = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAiTweakIdIsOwned(string? id, out bool owned)
        => ReadToolVerdict(SafetyTiersAbi, id, spanky_ai_tweak_id_is_owned, out owned);

    // Four arguments a machine write is handed: which bus a device id may name
    // before `pnputil /remove-device` runs, which manifest may be verified
    // before its asset is downloaded and run, which startup entry belongs to a
    // launcher whose enabled state is about to be written, and which card the
    // driver helper may be offered to. Every needle these rules search for is
    // ASCII, and the measured fact behind them is that the running ignore-case
    // comparer never folds a unit at or above U+0080 onto an ASCII one - so an
    // accented device name or a Czech path is answered here, not declined. A
    // line feed inside a process name would be read as the end of that name, a
    // NUL is something a C string cannot carry, and text the reader cannot take
    // in whole all keep the managed rule.
    private const uint PrivilegedArgumentGuardsAbi = 0x000D4100;

    internal static bool TryReadDeviceInstanceIdIsBusEnumeration(string? instanceId, out bool isBus)
        => ReadToolVerdict(
            PrivilegedArgumentGuardsAbi, instanceId,
            spanky_device_instance_id_is_bus_enumeration, out isBus);

    internal static bool TryReadGithubAssetManifestIsVerifiable(
        string? algorithm, string? signature, string? digest, out bool verifiable)
    {
        verifiable = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, algorithm, signature, digest)) return false;
        try
        {
            int verdict = spanky_github_asset_manifest_is_verifiable(
                algorithm!, signature!, digest!);
            if (verdict < 0) return false;
            verifiable = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLauncherStartupMatch(
        string? launcher, string? processNames, string? entryName, string? command,
        out bool matches)
    {
        matches = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, launcher, processNames, entryName, command))
            return false;
        try
        {
            int verdict = spanky_launcher_startup_matches(
                launcher!, processNames!, entryName!, command!);
            if (verdict < 0) return false;
            matches = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadGpuSupportsExostenza(string? vendor, string? name, out bool supported)
    {
        supported = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, vendor, name)) return false;
        try
        {
            int verdict = spanky_gpu_supports_exostenza(vendor!, name!);
            if (verdict < 0) return false;
            supported = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Three answers the power plan guard needs before it touches anything:
    // which registered Task Scheduler action is its own (the gate that lets a
    // task be replaced or deleted at all), which line of its own status log
    // proves a completed run, and whether a BCD value it was asked to delete is
    // still in the read-back. The host path, the flag text and the create
    // arguments stay managed - they are product, not a decision.
    private const uint PowerGuardGatesAbi = 0x000D4200;

    // The arity and types are unchanged from the CMD-era gate, so this keeps the
    // existing ABI bracket; only the meaning of the last two texts moved from
    // "system cmd.exe" plus "guard script" to "installed host" plus "mode flag".
    internal static bool TryReadGuardExecOwnership(
        string? command, string? trustedHost, string? arguments, string? flag,
        out bool owned, out string? guid)
    {
        owned = false;
        guid = null;
        if (!CanAskAbout(PowerGuardGatesAbi, command, trustedHost, arguments, flag)) return false;
        char[] buffer = new char[37];
        try
        {
            int verdict = spanky_guard_exec_owned_guid_utf16(
                command!, trustedHost!, arguments!, flag!, buffer, (uint)buffer.Length);
            if (verdict < 0) return false;
            if (verdict == 0) return true;
            owned = true;
            guid = new string(buffer, 0, 36);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A new operation, so a new bracket: the retired proof is a different
    // structural rule (a shell switch run and a quoted script), not a new meaning
    // of the four texts the host proof already reads.
    private const uint GuardLegacyCmdAbi = 0x000D8300;

    // Answers whether a registered task is the guard as earlier releases created
    // it. This is the migration gate: without it the retired tasks on every
    // upgraded machine stay unreplaceable, because replacing and deleting both
    // require proof that the task is ours.
    internal static bool TryReadLegacyGuardExecOwnership(
        string? command, string? trustedCmd, string? arguments, string? legacyScript,
        out bool owned, out string? guid)
    {
        owned = false;
        guid = null;
        if (!CanAskAbout(GuardLegacyCmdAbi, command, trustedCmd, arguments, legacyScript))
            return false;
        char[] buffer = new char[37];
        try
        {
            int verdict = spanky_guard_legacy_cmd_owned_guid_utf16(
                command!, trustedCmd!, arguments!, legacyScript!, buffer, (uint)buffer.Length);
            if (verdict < 0) return false;
            if (verdict == 0) return true;
            owned = true;
            guid = new string(buffer, 0, 36);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadGuardStatusLineIsSuccessful(
        string? line, string? expectedGuid, bool complete, out bool successful)
    {
        successful = false;
        if (!CanAskAbout(PowerGuardGatesAbi, line, expectedGuid)) return false;
        try
        {
            int verdict = spanky_guard_status_line_is_successful(line!, expectedGuid!, complete ? 1 : 0);
            if (verdict < 0) return false;
            successful = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadBcdSettingLinePresent(
        string? output, string? name, out bool present)
    {
        present = false;
        if (!CanAskAbout(PowerGuardGatesAbi, output, name)) return false;
        try
        {
            int verdict = spanky_bcd_setting_line_present(output!, name!);
            if (verdict < 0) return false;
            present = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Every text a multi-argument guard is asked about has to reach the core
    /// whole, because a refusal there is a partial answer and a partial answer
    /// is no verdict; `null` the managed rule would have taken as its own input
    /// stays with the managed rule too.
    private static bool CanAskAbout(uint requiredVersion, params string?[] texts)
    {
        if (!IsAvailable || Version < requiredVersion) return false;
        foreach (string? text in texts)
        {
            if (text is null || text.Contains('\0')) return false;
        }
        return true;
    }

    /// A tier number rather than a yes/no, where `-1` is the absence of a
    /// verdict and the caller's enum values are the answer.
    private static bool ReadToolTier(
        uint requiredVersion, string? text, Func<string, int> ask, out int level)
    {
        level = -1;
        if (!IsAvailable || Version < requiredVersion || text is null || text.Contains('\0'))
            return false;
        try
        {
            int answer = ask(text);
            if (answer < 0) return false;
            level = answer;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// One Google Drive file identifier per row, in the order the page links
    /// them - the order the download loop tries them in.
    internal static bool TryReadGoogleDriveFileIds(string? html, out IReadOnlyList<string> ids)
    {
        ids = Array.Empty<string>();
        if (!IsAvailable || Version < ToolOutputVerdictAbi || html is null || html.Contains('\0'))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_google_drive_file_ids_utf8(
                        html, buffer, capacity),
                    ref _googleDriveIdsHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            string payload = Encoding.UTF8.GetString(bytes);
            if (payload.Length == 0) return true;
            if (!payload.EndsWith('\n')) return false;
            var rows = new List<string>();
            foreach (string row in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (row.Contains('\t')) return false;
                rows.Add(row);
            }
            ids = rows;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryDetectCpuArchitecture(
        string? cpu, string? vendor, out string architecture)
    {
        architecture = string.Empty;
        if (!IsAvailable || Version < ToolOutputVerdictAbi ||
            cpu is null || vendor is null || cpu.Contains('\0') || vendor.Contains('\0'))
            return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_cpu_architecture_utf8(
                        cpu, vendor, buffer, capacity),
                    ref _cpuArchitectureHint, 256, out byte[] bytes))
                architecture = Encoding.UTF8.GetString(bytes);
            return !string.IsNullOrEmpty(architecture);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Codecs over text the caller already holds: the CLIXML message a redirected
    // PowerShell run leaves behind, the character class of a driver cache name,
    // and the direct executable a Run entry names. Each rule is a constant of
    // this application, so the native
    // answer is either exactly what the managed pattern would have said or no
    // answer at all - which is what an embedded NUL, a unit the two case models
    // could read differently, or a numeric entity body the managed parse trims or
    // signs keeps back. The caller then runs its own pattern, unchanged.
    private const uint MessageCodecAbi = 0x000D3700;

    // Three exports new to this batch, so they gate on their own ABI: an older
    // embedded DLL leaves every one of these three answers to the managed pattern.
    private const uint GpuCodecAbi = 0x000D7F00;

    private static int _powershellMessageHint = 4 * 1024;
    private static int _cacheNameHint = 64;
    private static int _startupExecutableHint = 512;

    internal static bool TryCleanPowerShellMessage(string? text, out string message)
        => ReadNativeCodec(text, spanky_clean_powershell_message_utf8,
            ref _powershellMessageHint, MessageCodecAbi, out message);

    internal static bool TryNormalizeNvidiaVersion(string? raw, out string version)
        => ReadNativeCodec(raw, spanky_normalize_nvidia_version_utf8,
            ref _cacheNameHint, GpuCodecAbi, out version);

    internal static bool TryCompareGpuVersions(System.Version candidate, System.Version installed, out bool newer)
    {
        newer = false;
        if (!IsAvailable || Version < GpuCodecAbi) return false;
        try
        {
            newer = spanky_gpu_version_newer(candidate.Major, candidate.Minor, candidate.Build, candidate.Revision,
                installed.Major, installed.Minor, installed.Build, installed.Revision) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryMakeAbsoluteGuru3d(string? href, out string url)
        => ReadNativeCodec(href, spanky_make_absolute_guru3d_utf8,
            ref _cacheNameHint, GpuCodecAbi, out url);

    internal static bool TrySanitizeReleaseSource(string? source, out string safeName)
        => ReadNativeCodec(source, spanky_sanitize_release_source_utf8,
            ref _cacheNameHint, MessageCodecAbi, out safeName);

    // An empty answer is "this entry names no direct executable", the same verdict
    // the managed scan returns as null; no answer at all is an entry too large or
    // too strange for the two engines to agree on.
    internal static bool TryReadStartupExecutable(string? command, out string executable)
        => ReadNativeCodec(command, spanky_read_startup_executable_utf8,
            ref _startupExecutableHint, MessageCodecAbi, out executable);

    private const uint TaskCommandAbi = 0x000D6C00;
    private static int _taskCommandHint = 512;

    internal static bool TryReadTaskCommand(string? file, out string command)
        => ReadNativeCodec(file, spanky_read_task_command_utf8,
            ref _taskCommandHint, TaskCommandAbi, out command);

    // Captures over tool output and over the argument strings this application
    // wrote itself. Each answers with the text the managed capture group would
    // have held, so `int.TryParse` stays with the caller: a run it rejects is
    // unknown on both sides. An empty answer is the verdict
    // "no such capture in this text", which is what the managed match returns
    // when it does not succeed; only a text the two engines could read
    // differently, or one too large for the export, gives no answer at all.
    private const uint ToolTextCaptureAbi = 0x000D3800;
    private const uint CaptureTrimNotify = 1;
    private const uint CaptureLastAccess = 2;

    private static int _toolCaptureHint = 32;
    private static int _acValueFieldsHint = 512;

    internal static bool TryReadTrimNotifyDigit(string? output, out string digit)
        => ReadNativeCodec(output, (text, buffer, capacity) =>
            spanky_read_tool_text_capture_utf8(text, CaptureTrimNotify, buffer, capacity),
            ref _toolCaptureHint, ToolTextCaptureAbi, out digit);

    internal static bool TryReadLastAccessDigits(string? output, out string digits)
        => ReadNativeCodec(output, (text, buffer, capacity) =>
            spanky_read_tool_text_capture_utf8(text, CaptureLastAccess, buffer, capacity),
            ref _toolCaptureHint, ToolTextCaptureAbi, out digits);

    internal static bool TryReadSetAcValueFields(
        string? args, out string subgroup, out string setting, out string value)
    {
        subgroup = setting = value = string.Empty;
        if (!ReadNativeCodec(args, spanky_read_set_ac_value_args_utf8,
                ref _acValueFieldsHint, ToolTextCaptureAbi, out string row))
            return false;
        if (row.Length == 0) return true;
        // A field is `\S+`, so neither tab nor newline can appear inside one and
        // the row of three is what it claims to be.
        string[] fields = row.TrimEnd('\n').Split('\t');
        if (fields.Length != 3) return false;
        subgroup = fields[0];
        setting = fields[1];
        value = fields[2];
        return true;
    }

    private static bool ReadNativeCodec(
        string? text, Func<string, nint, nuint, nint> ask,
        ref int hintBytes, uint requiredAbi, out string value)
    {
        value = string.Empty;
        if (!IsAvailable || Version < requiredAbi || text is null || text.Contains('\0'))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => ask(text, buffer, capacity),
                    ref hintBytes, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            value = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
