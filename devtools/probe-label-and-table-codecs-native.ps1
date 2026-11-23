# Dávka 90 differential probe: labels, interrupt grouping and the winget table.
# Runs the production native exports through the production wrapper code and
# compares against verbatim copies of the managed implementations.
$ErrorActionPreference = 'Stop'
$source = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class Probe90
{
    const string Dll = @"V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    static extern nint spanky_format_power_value_utf8(string id, int value, int hasValue, nint buffer, nuint capacity);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern nint spanky_format_interrupt_policy_utf8(int policy, int hasValue, nint buffer, nuint capacity);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    static extern nint spanky_classify_interrupt_device_utf8(string? deviceClass, string? friendlyName, nint buffer, nuint capacity);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    static extern nint spanky_parse_winget_upgrade_rows_utf8(string text, nint buffer, nuint capacity);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint spanky_native_version();

    // ---- copies of the production read loop and cell grammar ----
    static bool TryReadUtf8Snapshot(Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        nint capacity = hintBytes;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (capacity <= 0 || capacity > maxBytes) return false;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                nint written = read(buffer, (nuint)capacity);
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxBytes) return false;
                    if (needed > hintBytes) hintBytes = (int)needed;
                    capacity = (nint)needed;
                    continue;
                }
                if (written < 0) return false;
                payload = new byte[(int)written];
                if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return false;
    }

    static string? DecodeCell(string cell)
    {
        if (cell == "-") return null;
        if (cell == "~") return string.Empty;
        if (cell.StartsWith("^-", StringComparison.Ordinal) || cell.StartsWith("^~", StringComparison.Ordinal))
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
            sb.Append(cell[i]);
        }
        return sb.ToString();
    }

    static char? CellEscape(char c) => c switch
    {
        '^' => '^',
        'I' => '\t',
        'J' => '\n',
        'M' => '\r',
        'Z' => '\0',
        _ => null,
    };

    // ---- copies of the production wrappers (the wiring under test) ----
    static int powerLabelHint = 64;
    static int policyLabelHint = 64;
    static int deviceGroupHint = 64;
    static int tableRowsHint = 64 * 1024;

    static bool TryFormatPowerValue(string id, int? value, out string label)
    {
        label = string.Empty;
        if (string.IsNullOrEmpty(id)) return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_power_value_utf8(
                        id, value ?? 0, value is null ? 0 : 1, buffer, capacity),
                    ref powerLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch { return false; }
    }

    static bool TryFormatInterruptPolicy(int? policy, out string label)
    {
        label = string.Empty;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_interrupt_policy_utf8(
                        policy ?? 0, policy is null ? 0 : 1, buffer, capacity),
                    ref policyLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch { return false; }
    }

    static bool TryClassifyInterruptDevice(string? deviceClass, string? friendlyName, out string category)
    {
        category = string.Empty;
        if ((deviceClass?.Contains('\0') ?? false) || (friendlyName?.Contains('\0') ?? false)) return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_classify_interrupt_device_utf8(
                        deviceClass, friendlyName, buffer, capacity),
                    ref deviceGroupHint, 256, out byte[] bytes))
                return false;
            category = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch { return false; }
    }

    static bool TryParseWingetUpgradeTable(string? text, out IReadOnlyList<WingetUpgradeItem>? items)
    {
        items = null;
        if (text?.Contains('\0') ?? false) return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_parse_winget_upgrade_rows_utf8(
                        text ?? string.Empty, buffer, capacity),
                    ref tableRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            string payload = Encoding.UTF8.GetString(bytes);
            if (payload.Length == 0)
            {
                items = Array.Empty<WingetUpgradeItem>();
                return true;
            }
            if (!payload.EndsWith('\n')) return false;
            var rows = new List<WingetUpgradeItem>();
            foreach (string line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 5) return false;
                string? name = DecodeCell(cells[0]);
                string? id = DecodeCell(cells[1]);
                string? installed = DecodeCell(cells[2]);
                string? available = DecodeCell(cells[3]);
                string? source = DecodeCell(cells[4]);
                if (name is null || id is null || installed is null || available is null || source is null)
                    return false;
                rows.Add(new WingetUpgradeItem(name, id, installed, available, source));
            }
            items = rows;
            return true;
        }
        catch { return false; }
    }

    // ---- verbatim copies of the managed implementations being replaced ----
    static string ManagedFormatValue(string id, int? value)
    {
        if (value is null) return "Nedostupné";
        return id switch
        {
            "cpu-min" or "cpu-max" or "core-park-min" or "core-park-max" or "core-park" or "perf-inc-threshold" or "perf-dec-threshold" or "latency-unpark" or "latency-perf" or "idle-promote" or "idle-demote" => value + " %",
            "boost" => value == 4 ? "Efficient Aggressive" : value == 2 ? "Aggressive" : "Hodnota " + value,
            "epp" or "latency-epp" or "epp-zero" => value.ToString(),
            "cppc-autonomous" => value == 1 ? "Enabled" : "Disabled",
            "perf-inc-policy" => value == 2 ? "Rocket" : value == 0 ? "Ideal" : value == 1 ? "Single" : "Policy " + value,
            "perf-dec-policy" => value == 0 ? "Ideal" : value == 2 ? "Rocket" : value == 1 ? "Single" : "Policy " + value,
            "perf-check" => value + " ms",
            "core-park-inc-policy" => value == 2 ? "All possible cores" : "Policy " + value,
            "core-park-dec-policy" => value == 0 ? "Ideal cores" : "Policy " + value,
            "core-park-inc-time" or "core-park-dec-time" => value + " interval",
            "duty-cycling" => value == 0 ? "Disabled" : "Enabled",
            "cpu-idle" => value == 0 ? "Enabled" : "Disabled",
            "cooling" => value == 1 ? "Active" : "Passive",
            "aspm" => value == 0 ? "Off" : "Power saving",
            "disk" or "display" or "sleep" or "hibernate" => value == 0 ? "Never" : value + " s",
            "wake-timers" => value == 2 ? "Important only" : value == 1 ? "Enabled" : "Disabled",
            "hybrid-sleep" or "away-mode" => value == 0 ? "Off" : "On",
            "usb" => value == 0 ? "Disabled" : "Enabled",
            "wifi" => value == 0 ? "Maximum Performance" : "Power saving " + value,
            "video-bias" => value == 1 ? "Performance" : "Power saving",
            "video-mode" => value == 0 ? "Optimize quality" : value == 1 ? "Balanced" : "Power saving",
            "boost-aggressive" => value == 2 ? "Aggressive" : value == 4 ? "Efficient Aggressive" : "Hodnota " + value,
            _ => value.ToString()
        };
    }

    static string ManagedFormatPolicy(int? policy) => policy switch
    {
        null => "Windows / driver default",
        0 => "Machine default",
        1 => "All close processors",
        2 => "One close processor",
        3 => "All processors",
        4 => "Specified processors",
        5 => "Spread messages across processors",
        _ => "Policy " + policy
    };

    static string? ManagedClassify(string? clsRaw, string? nameRaw)
    {
        string cls = clsRaw ?? string.Empty;
        string name = nameRaw ?? string.Empty;
        if (cls.Equals("Display", StringComparison.OrdinalIgnoreCase)) return "GPU";
        if (cls.Equals("Net", StringComparison.OrdinalIgnoreCase)) return "NIC";
        if (name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("NVM Express", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("SCSIAdapter", StringComparison.OrdinalIgnoreCase))
            return "NVMe / Storage";
        if (name.Contains("USB", StringComparison.OrdinalIgnoreCase) &&
            name.Contains("Controller", StringComparison.OrdinalIgnoreCase))
            return "USB Controller";
        return null;
    }

    static string ManagedSlice(string text, int start, int end)
    {
        if (start >= text.Length || end <= start) return string.Empty;
        int length = Math.Min(end, text.Length) - start;
        return text.Substring(start, length).Trim();
    }

    static IReadOnlyList<WingetUpgradeItem> ManagedParseUpgradeTable(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<WingetUpgradeItem>();
        string[] lines = text.Replace("\r", string.Empty).Split('\n');
        int separator = Array.FindIndex(lines, line =>
        {
            string compact = line.Replace(" ", string.Empty).Trim();
            return compact.Length >= 8 && compact.All(c => c == '-');
        });
        if (separator < 1) return Array.Empty<WingetUpgradeItem>();

        string header = lines[separator - 1];
        int idStart = header.IndexOf("Id", StringComparison.OrdinalIgnoreCase);
        int installedStart = header.IndexOf("Version", StringComparison.OrdinalIgnoreCase);
        int availableStart = header.IndexOf("Available", StringComparison.OrdinalIgnoreCase);
        int sourceStart = header.IndexOf("Source", StringComparison.OrdinalIgnoreCase);
        if (idStart <= 0 || installedStart <= idStart || availableStart <= installedStart || sourceStart <= availableStart)
            return Array.Empty<WingetUpgradeItem>();
        var items = new List<WingetUpgradeItem>();
        for (int i = separator + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("The following", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("No applicable", StringComparison.OrdinalIgnoreCase)) break;
            if (line.Length <= sourceStart) continue;

            string name = ManagedSlice(line, 0, idStart);
            string id = ManagedSlice(line, idStart, installedStart);
            string installed = ManagedSlice(line, installedStart, availableStart);
            string available = ManagedSlice(line, availableStart, sourceStart);
            string source = line[sourceStart..].Trim();
            if (name.Length == 0 || id.Length == 0 || available.Length == 0) continue;
            items.Add(new WingetUpgradeItem(name, id, installed, available, source));
        }
        return items;
    }

    public sealed class WingetUpgradeItem
    {
        public WingetUpgradeItem(string name, string id, string installedVersion, string availableVersion, string source)
        { Name = name; Id = id; InstalledVersion = installedVersion; AvailableVersion = availableVersion; Source = source; }
        public string Name { get; }
        public string Id { get; }
        public string InstalledVersion { get; }
        public string AvailableVersion { get; }
        public string Source { get; }
    }

    // ---- corpora ----
    static string Header(bool lower, bool misordered, bool noSource)
    {
        string names = lower ? "  name" : "  Name";
        string rule = misordered
            ? names.PadRight(35) + "Source".PadRight(29) + "Available".PadRight(15) + "Version".PadRight(15) + "Id"
            : names.PadRight(35) + "Id".PadRight(29) + "Version".PadRight(15) + "Available".PadRight(15) + (noSource ? "Zdroj" : "Source");
        return rule;
    }

    static string Row(string name, string id, string installed, string available, string source) =>
        name.PadRight(35) + id.PadRight(29) + installed.PadRight(15) + available.PadRight(15) + source;

    static string Table(string header, string rule, IEnumerable<string> rows, bool crlf, bool trailingNewline)
    {
        var sb = new StringBuilder();
        string end = crlf ? "\r\n" : "\n";
        sb.Append(header).Append(end);
        sb.Append(rule).Append(end);
        foreach (string row in rows) sb.Append(row).Append(end);
        if (!trailingNewline) sb.Length -= end.Length;
        return sb.ToString();
    }

    public static string Run(string stateSourcePath)
    {
        var report = new StringBuilder();
        report.Append("abi=0x").Append(spanky_native_version().ToString("X8")).Append(' ');

        int powerCases = 0, powerDiffs = 0, powerFallback = 0, powerKnownFallback = 0;
        int policyCases = 0, policyDiffs = 0;
        int groupCases = 0, groupDiffs = 0, groupFallback = 0, groupKnownFallback = 0;
        int tableCases = 0, tableDiffs = 0, tableFallback = 0, tableRows = 0, tableRefusedRows = 0;

        // The identifier corpus is the production catalog, not a guess about it.
        var ids = new List<string>();
        foreach (Match match in Regex.Matches(File.ReadAllText(stateSourcePath), @"new\(""([a-z0-9\-]+)"""))
            ids.Add(match.Groups[1].Value);
        int productionIds = ids.Count;
        ids.AddRange(new[]
        {
            "cpu_min", "CPU-MIN", " cpu-min", "cpu-min ", "disk2", "zzz-unknown", "",
            new string('x', 128), new string('y', 400), "řev-lab", "e\u0301xpr",
            "A" + char.ConvertFromUtf32(0x1F600),
        });
        int?[] values = new int?[] { null, -1, 0, 1, 2, 3, 4, 5, 6, 7, 100, 1200, 2147483647, -2147483648 };
        int ordinal = 0;
        foreach (string id in ids)
        {
            bool production = ordinal < productionIds;
            ordinal++;
            foreach (int? value in values)
            {
                powerCases++;
                bool ok = TryFormatPowerValue(id, value, out string native);
                string managed = ManagedFormatValue(id, value);
                if (!ok)
                {
                    // A no-verdict answer must land on the managed wording.
                    ok = true;
                    native = managed;
                    powerFallback++;
                    if (production) powerKnownFallback++;
                }
                if (!string.Equals(native, managed, StringComparison.Ordinal))
                {
                    powerDiffs++;
                    if (powerDiffs <= 5)
                        report.Append("[power] ").Append(id).Append('=').Append(value)
                               .Append(" native=<").Append(native).Append("> managed=<").Append(managed).Append("> ");
                }
            }
        }

        int?[] policies = new int?[] { null, -2147483648, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 42, 2147483647 };
        foreach (int? policy in policies)
        {
            policyCases++;
            bool ok = TryFormatInterruptPolicy(policy, out string native);
            string managed = ManagedFormatPolicy(policy);
            if (!ok || !string.Equals(native, managed, StringComparison.Ordinal))
            {
                policyDiffs++;
                report.Append("[policy] ").Append(policy).Append(" ok=").Append(ok)
                      .Append(" native=<").Append(native).Append("> managed=<").Append(managed).Append("> ");
            }
        }

        var pairs = new (string?, string?)[]
        {
            ("Display", "AMD Radeon 780M Graphics"), ("display", "RADAEN"), ("DISPLAY ", "Radeon"),
            ("Net", "Wi-Fi 6E Adapter"), ("NET", null), ("network", "Intel I225-V"),
            ("SCSIAdapter", "Anything"), ("DiskDrive", "Samsung NVMe SSD"),
            ("DiskDrive", "NVM Express Controller"), ("DiskDrive", "nvme express"),
            ("USB", "USB Type-C Controller"), ("USB", "USB 3.0 Hub"),
            ("mshid_usb_devices", "USB Input Device"), ("HIDClass", "HID-compliant mouse"),
            ("Bluetooth", "Generic Radio"), ("", ""), (null, null), (null, "nvme"),
            ("DisplayOther", "Radeon"), ("Volume", "my d\u0131sk nvme"),
            ("M\u00C9DIA", "\u00DF NFC"), ("Procesor", "AMD Ryzen 9 \u0159adi\u010D nvme"),
            ("A" + char.ConvertFromUtf32(0x1F600) + "B", "controller usb"),
            (new string('c', 300), "nvme"), ("Display", new string('n', 1025) + "nvme"),
            ("USB", "Controller\u0000hidden"), ("USB", "Controller\twith tab"),
            ("NVMe", "Disk"), ("nvme", "NVMe"),
        };
        foreach ((string? cls, string? name) in pairs)
        {
            groupCases++;
            bool ok = TryClassifyInterruptDevice(cls, name, out string native);
            string? managed = ManagedClassify(cls, name);
            if (!ok)
            {
                ok = true;
                native = managed;
                groupFallback++;
                if (managed != null) groupKnownFallback++;
                string clsTag = cls == null ? "null" : cls.Substring(0, Math.Min(12, cls.Length));
                string nameTag = name == null ? "null" : name.Substring(0, Math.Min(12, name.Length));
                report.Append("{").Append(clsTag).Append("/").Append(nameTag).Append("} ");
            }
            else native = native.Length == 0 ? (string?)null : native;
            if (!string.Equals(native, managed, StringComparison.Ordinal))
            {
                groupDiffs++;
                report.Append("[group] cls=<")
                      .Append(cls is null ? "null" : (cls.Length > 24 ? cls[..24] : cls))
                      .Append("> native=<").Append(native ?? "null").Append("> managed=<").Append(managed ?? "null").Append("> ");
            }
        }

        string rule = "  -------------------------------- ------------ ---------------- ------------ -------";
        var tables = new List<(string Label, string? Text)>
        {
            ("empty", ""),
            ("whitespace", "   \t "),
            ("no-table", "Nothing to upgrade.\n"),
            ("one-row", Table(Header(false, false, false), rule, new[] { Row("  Microsoft Visual Studio Code", "Microsoft.VisualStudioCode", "1.85.0", "1.86.2", "winget") }, false, true)),
            ("crlf", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, true, true)),
            ("no-trailing-newline", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, false)),
            ("lower-header", Table(Header(true, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("misordered", Table(Header(false, true, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("no-source-word", Table(Header(false, false, true), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("short-rule", Table(Header(false, false, false), "  ------- ------ ------ ------ -----", new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("tab-rule", Table(Header(false, false, false), "  --------------------------------\t", new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("nbsp-rule", Table(Header(false, false, false), "  ------\u00A0----------------------", new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("blank-rows", Table(Header(false, false, false), rule, new[] { "", "   ", Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("empty-installed", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "", "1.1", "winget") }, false, true)),
            ("empty-available", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "", "winget") }, false, true)),
            ("empty-name", Table(Header(false, false, false), rule, new[] { Row("", "Code.Id", "1.0", "1.1", "winget") }, false, true)),
            ("empty-id", Table(Header(false, false, false), rule, new[] { Row("  Code", "", "1.0", "1.1", "winget") }, false, true)),
            ("empty-source", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "") }, false, true)),
            ("overflow-name", Table(Header(false, false, false), rule, new[] { Row("  A name far longer than the name column", "1.0", "1.0", "1.1", "winget") }, false, true)),
            ("short-line", Table(Header(false, false, false), rule, new[] { "  Short                             Short", Row("  Full", "Full.Id", "1.0", "1.1", "winget") }, false, true)),
            ("no-applicable", Table(Header(false, false, false), rule, new[] { Row("  A", "A", "1.0", "1.1", "winget"), "No applicable upgrade candidates were found.", Row("  B", "B", "1.0", "1.1", "winget") }, false, true)),
            ("the-following", Table(Header(false, false, false), rule, new[] { Row("  A", "A", "1.0", "1.1", "winget"), "The following packages have available upgrades:", Row("  B", "B", "1.0", "1.1", "winget") }, false, true)),
            ("case-trailer", Table(Header(false, false, false), rule, new[] { "NO APPLICABLE x", Row("  B", "B", "1.0", "1.1", "winget") }, false, true)),
            ("sigils", Table(Header(false, false, false), rule, new[] { Row("  -dash-start", "~tilde", "^caret", "1.1", "winget"), Row("  Normal", "Id", "1.0", "1.1", "-source") }, false, true)),
            ("tab-in-name", Table(Header(false, false, false), rule, new[] { Row("  Na\u009Dme\twith tab", "Id", "1.0", "1.1", "winget") }, false, true)),
            ("nul-in-name", Table(Header(false, false, false), rule, new[] { Row("  Name\u0000hidden", "Id", "1.0", "1.1", "winget") }, false, true)),
            ("diacritics", Table(Header(false, false, false), rule, new[] { Row("  Kontrola piln\u00FDch v\u011Bt\u00ED", "Fiala.Bal\u00EDK", "1,0", "2,0", "msstore") }, false, true)),
            ("combining", Table(Header(false, false, false), rule, new[] { Row("  expo\u0072\u0065t Combining", "Id", "1.0", "1.1", "winget") }, false, true)),
            ("astral", Table(Header(false, false, false), rule, new[] { Row("  A" + char.ConvertFromUtf32(0x1F600) + "BC", "Id", "1.0", "1.1", "winget") }, false, true)),
            ("unpaired", Table(Header(false, false, false), rule, new[] { Row("  Bad" + (char)0xD800, "Id", "1.0", "1.1", "winget") }, false, true)),
            ("unpaired-tail", Table(Header(false, false, false) + (char)0xDC00, rule, new[] { Row("  Ok", "Id", "1.0", "1.1", "winget") }, false, true)),
            ("many-rows", Table(Header(false, false, false), rule, Enumerable.Range(0, 300).Select(i => Row("  Package " + i, "Package." + i, i + ".0", i + ".1", i % 3 == 0 ? "winget" : "msstore")), false, true)),
            ("leading-blank-lines", Table(Header(false, false, false), rule, new[] { Row("  Code", "Code.Id", "1.0", "1.1", "winget") }, false, true).Insert(0, "\n\n")),
            ("only-header-rule", Table(Header(false, false, false), rule, Array.Empty<string>(), false, true)),
        };
        tables.Add(("separator-first-line", rule + "\n" + Header(false, false, false) + "\n  Code  Id  1.0  1.1  winget\n"));

        foreach ((string label, string? text) in tables)
        {
            tableCases++;
            bool ok = TryParseWingetUpgradeTable(text, out IReadOnlyList<WingetUpgradeItem>? rows);
            IReadOnlyList<WingetUpgradeItem> managed = ManagedParseUpgradeTable(text ?? string.Empty);
            if (!ok)
            {
                tableFallback++;
                if (managed.Count > 0) tableRefusedRows++;
                rows = managed;
            }
            if (rows!.Count != managed.Count)
            {
                tableDiffs++;
                report.Append("[table:").Append(label).Append("] count native=").Append(rows.Count)
                      .Append(" managed=").Append(managed.Count).Append(' ');
                continue;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                tableRows++;
                if (!Same(rows[i], managed[i]))
                {
                    tableDiffs++;
                    if (tableDiffs <= 6)
                        report.Append("[table:").Append(label).Append("#").Append(i).Append("] native=<")
                              .Append(string.Join("|", Describe(rows[i]))).Append("> managed=<")
                              .Append(string.Join("|", Describe(managed[i]))).Append("> ");
                }
            }
        }

        report.Append("power=").Append(powerCases - powerFallback).Append('/').Append(powerCases)
              .Append(" fallback=").Append(powerFallback).Append(" fallbackProduction=").Append(powerKnownFallback)
              .Append(" diff=").Append(powerDiffs)
              .Append(" | policy=").Append(policyCases).Append(" diff=").Append(policyDiffs)
              .Append(" | group=").Append(groupCases - groupFallback).Append('/').Append(groupCases)
              .Append(" fallback=").Append(groupFallback).Append(" fallbackWithLabel=").Append(groupKnownFallback)
              .Append(" diff=").Append(groupDiffs)
              .Append(" | table=").Append(tableCases - tableFallback).Append('/').Append(tableCases)
              .Append(" fallback=").Append(tableFallback).Append(" fallbackWithRows=").Append(tableRefusedRows)
              .Append(" rows=").Append(tableRows)
              .Append(" diff=").Append(tableDiffs);
        return report.ToString();
    }

    static string[] Describe(WingetUpgradeItem item) => new[]
    {
        Show(item.Name), Show(item.Id), Show(item.InstalledVersion), Show(item.AvailableVersion), Show(item.Source),
    };

    static string Show(string value) => value.Replace("\t", "\\t").Replace("\0", "\\0").Replace("\r", "\\r").Replace("\n", "\\n");

    static bool Same(WingetUpgradeItem a, WingetUpgradeItem b) =>
        string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
        string.Equals(a.Id, b.Id, StringComparison.Ordinal) &&
        string.Equals(a.InstalledVersion, b.InstalledVersion, StringComparison.Ordinal) &&
        string.Equals(a.AvailableVersion, b.AvailableVersion, StringComparison.Ordinal) &&
        string.Equals(a.Source, b.Source, StringComparison.Ordinal);
}
'@

$ErrorActionPreference = 'Stop'
$dll = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
if (-not (Test-Path $dll)) { throw "missing $dll" }
$stateSource = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Services\PowerPlanStateService.cs'
Add-Type -Language CSharp -IgnoreWarnings -TypeDefinition $source
[Probe90]::Run($stateSource)
