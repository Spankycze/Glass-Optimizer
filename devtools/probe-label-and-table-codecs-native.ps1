# Dávka 90 differential probe: labels and interrupt grouping.
# Runs the production native exports through the production wrapper code and
# compares against verbatim copies of the managed implementations.
$ErrorActionPreference = 'Stop'
$source = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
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

    // ---- copies of the production wrappers (the wiring under test) ----
    static int powerLabelHint = 64;
    static int policyLabelHint = 64;
    static int deviceGroupHint = 64;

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

    public static string Run(string stateSourcePath)
    {
        var report = new StringBuilder();
        report.Append("abi=0x").Append(spanky_native_version().ToString("X8")).Append(' ');

        int powerCases = 0, powerDiffs = 0, powerFallback = 0, powerKnownFallback = 0;
        int policyCases = 0, policyDiffs = 0;
        int groupCases = 0, groupDiffs = 0, groupFallback = 0, groupKnownFallback = 0;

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

        report.Append("power=").Append(powerCases - powerFallback).Append('/').Append(powerCases)
              .Append(" fallback=").Append(powerFallback).Append(" fallbackProduction=").Append(powerKnownFallback)
              .Append(" diff=").Append(powerDiffs)
              .Append(" | policy=").Append(policyCases).Append(" diff=").Append(policyDiffs)
              .Append(" | group=").Append(groupCases - groupFallback).Append('/').Append(groupCases)
              .Append(" fallback=").Append(groupFallback).Append(" fallbackWithLabel=").Append(groupKnownFallback)
              .Append(" diff=").Append(groupDiffs);
        return report.ToString();
    }
}
'@

$ErrorActionPreference = 'Stop'
$dll = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
if (-not (Test-Path $dll)) { throw "missing $dll" }
$stateSource = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Services\PowerPlanStateService.cs'
Add-Type -Language CSharp -IgnoreWarnings -TypeDefinition $source
[Probe90]::Run($stateSource)
