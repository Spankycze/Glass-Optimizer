param([switch]$Quick)
$ErrorActionPreference = 'Stop'

# Four of the remaining managed regular expressions ask a question of text a
# tool has already handed the caller: bcdedit, netsh, a Guru3D page and a WMI
# CPU name. Porting the question is only defensible if the answer cannot drift,
# so the probe compares both engines over every UTF-16 unit a text can be built
# from - whitespace gap, line terminator, ignore-case position, digit position,
# transition word and identifier character class - plus the shapes the
# production callers actually receive. A unit the native side abstains on is a
# refusal, never a difference; the refusal list is printed so the abstaining
# class is visible instead of assumed.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class ToolOutputProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int spanky_read_bcd_hypervisor_off(string text);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int spanky_read_bcd_timer_override(string text);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int spanky_read_ipv6_transition_disabled(string text);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_read_google_drive_file_ids_utf8(string html, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_read_cpu_architecture_utf8(string cpu, string vendor, nint buffer, nuint capacity);

    // The managed rules, copied from the call sites they replaced.
    private static readonly Regex HyperOff = new Regex(@"(?im)^\s*hypervisorlaunchtype\s+Off\s*$");
    private static readonly Regex DynamicTick = new Regex(@"(?im)^\s*disabledynamictick\s+Yes\s*$");
    private static readonly Regex PlatformClock = new Regex(@"(?im)^\s*useplatformclock\s+(Yes|True|No|False)\s*$");
    private static readonly Regex Transition = new Regex(
        "(?im)(teredo|isatap|6to4|privacy|temporary|randomize).*?(disabled|zaká|vypnut)");
    private static readonly Regex RyzenNew = new Regex(@"Ryzen\s+(7|9|5|3)\s+[789]\d{3}", RegexOptions.IgnoreCase);
    private static readonly Regex RyzenOld = new Regex(@"Ryzen\s+(7|9|5|3)\s+[35]\d{3}", RegexOptions.IgnoreCase);
    private static readonly Regex IntelHybrid = new Regex(@"i[3579]-1[2-9]\d{3}", RegexOptions.IgnoreCase);
    private static readonly Regex DriveId = new Regex(@"drive\.google\.com/file/d/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);

    private static string ManagedArchitecture(string cpu, string vendor)
    {
        if (vendor == "AMD")
        {
            if (RyzenNew.IsMatch(cpu) || cpu.Contains("Ryzen 9 9", StringComparison.OrdinalIgnoreCase))
                return "AMD Ryzen 7000/9000";
            if (RyzenOld.IsMatch(cpu)) return "AMD Ryzen 3000/5000";
            return "AMD";
        }
        if (vendor == "Intel")
        {
            if (cpu.Contains("Core Ultra", StringComparison.OrdinalIgnoreCase) || IntelHybrid.IsMatch(cpu))
                return "Intel Hybrid";
            return "Intel";
        }
        return "Generic";
    }

    private static string ManagedIdentifierRows(string html) =>
        string.Join("\n", DriveId.Matches(html).Select(match => match.Groups[1].Value).Distinct()) +
        (DriveId.Matches(html).Count > 0 ? "\n" : string.Empty);

    // The production reader never asks for a size first: it hands over a buffer
    // big enough for any answer, so a negative return there is only ever the
    // exports' own refusal. The probe reads the same way, otherwise an empty but
    // legitimate answer would look like a refusal here and not in the app.
    private static readonly nint Scratch = Marshal.AllocHGlobal(1 << 20);
    private static readonly nuint ScratchCapacity = 1u << 20;

    private static string ReadText(Func<nint, nuint, nint> read)
    {
        nint written = read(Scratch, ScratchCapacity);
        if (written < 0) return null;
        byte[] bytes = new byte[written];
        if (written > 0) Marshal.Copy(Scratch, bytes, 0, (int)written);
        return Encoding.UTF8.GetString(bytes);
    }

    private static string NativeArchitecture(string cpu, string vendor) => ReadText(
        (buffer, capacity) => spanky_read_cpu_architecture_utf8(cpu, vendor, buffer, capacity));

    private static string NativeIdentifierRows(string html) => ReadText(
        (buffer, capacity) => spanky_read_google_drive_file_ids_utf8(html, buffer, capacity));

    private static long verdicts, verdictDiffs, verdictRefusals, verdictAsciiRefusals;
    private static long texts, textDiffs, textRefusals, textAsciiRefusals;
    private static readonly List<string> failures = new List<string>();
    private static readonly List<string> auditLines = new List<string>();

    private static bool IsAscii(string text)
    {
        foreach (char unit in text) if (unit > (char)0x7F) return false;
        return true;
    }

    private static string Show(string text)
    {
        if (text is null) return "<none>";
        var builder = new StringBuilder();
        foreach (char unit in text.Length > 120 ? text[..120] : text)
        {
            if (unit == '\n') builder.Append("+LF+");
            else if (unit == '\r') builder.Append("+CR+");
            else if (unit == '\t') builder.Append("+TAB+");
            else if (unit < (char)0x20 || unit > (char)0x7E) builder.Append("+U").Append(((int)unit).ToString("X4")).Append("+");
            else builder.Append(unit);
        }
        if (text.Length > 120) builder.Append("...");
        return builder.ToString();
    }

    private static string UnitRanges(List<int> units)
    {
        if (units.Count == 0) return "none";
        var parts = new List<string>();
        int start = units[0], previous = units[0];
        for (int index = 1; index <= units.Count; index++)
        {
            bool closed = index == units.Count || units[index] != previous + 1;
            if (closed)
            {
                parts.Add(start == previous
                    ? "0x" + start.ToString("X4")
                    : "0x" + start.ToString("X4") + "-0x" + previous.ToString("X4"));
                if (index < units.Count) { start = units[index]; previous = units[index]; }
            }
            else previous = units[index];
        }
        string joined = string.Join(",", parts);
        return joined.Length > 420 ? joined[..420] + "..." : joined;
    }

    private static void AuditVerdicts(
        string name, Func<char, string> build, Func<string, bool> managed, Func<string, int> native)
    {
        var refusedUnits = new List<int>();
        long differences = 0, compared = 0;
        for (int unit = 1; unit <= 0xFFFF; unit++)
        {
            string text = build((char)unit);
            int answer = native(text);
            if (answer < 0)
            {
                refusedUnits.Add(unit);
                verdictRefusals++;
                if (IsAscii(text)) verdictAsciiRefusals++;
                continue;
            }
            compared++;
            verdicts++;
            if (managed(text) != (answer != 0))
            {
                differences++;
                verdictDiffs++;
                if (failures.Count < 12)
                    failures.Add("DIFF " + name + " unit=0x" + unit.ToString("X4") + " text=" + Show(text));
            }
        }
        auditLines.Add("AUDIT " + name + " compared=" + compared + " refused=" + refusedUnits.Count +
            " differences=" + differences + " refusedUnits=" + UnitRanges(refusedUnits));
    }

    private static void AuditTexts(
        string name, Func<char, string> build, Func<string, string> managed, Func<string, string> native)
    {
        var refusedUnits = new List<int>();
        long differences = 0, compared = 0;
        for (int unit = 1; unit <= 0xFFFF; unit++)
        {
            string text = build((char)unit);
            string answer = native(text);
            if (answer is null)
            {
                refusedUnits.Add(unit);
                textRefusals++;
                if (IsAscii(text)) textAsciiRefusals++;
                continue;
            }
            compared++;
            texts++;
            string wanted = managed(text);
            if (wanted != answer)
            {
                differences++;
                textDiffs++;
                if (failures.Count < 12)
                    failures.Add("DIFF " + name + " unit=0x" + unit.ToString("X4") + " text=" + Show(text) +
                        " managed=" + Show(wanted) + " native=" + Show(answer));
            }
        }
        auditLines.Add("AUDIT " + name + " compared=" + compared + " refused=" + refusedUnits.Count +
            " differences=" + differences + " refusedUnits=" + UnitRanges(refusedUnits));
    }

    private static void CheckVerdict(
        string rule, string text, Func<string, bool> managed, Func<string, int> native)
    {
        int answer = native(text);
        if (answer < 0)
        {
            verdictRefusals++;
            if (IsAscii(text)) verdictAsciiRefusals++;
            Console.WriteLine("  fallback " + rule + " text=" + Show(text));
            return;
        }
        verdicts++;
        bool wanted = managed(text);
        if (wanted != (answer != 0))
        {
            verdictDiffs++;
            failures.Add("PROD-DIFF " + rule + " managed=" + wanted + " native=" + answer + " text=" + Show(text));
        }
    }

    private static void CheckArchitecture(string cpu, string vendor)
    {
        string answer = NativeArchitecture(cpu, vendor);
        if (answer is null)
        {
            textRefusals++;
            if (IsAscii(cpu) && IsAscii(vendor)) textAsciiRefusals++;
            Console.WriteLine("  fallback cpu=" + Show(cpu) + " vendor=" + Show(vendor));
            return;
        }
        texts++;
        string wanted = ManagedArchitecture(cpu, vendor);
        if (wanted != answer)
        {
            textDiffs++;
            failures.Add("PROD-DIFF cpu=" + Show(cpu) + " vendor=" + Show(vendor) +
                " managed=" + wanted + " native=" + answer);
        }
    }

    private static void CheckIdentifierRows(string html)
    {
        string answer = NativeIdentifierRows(html);
        if (answer is null)
        {
            textRefusals++;
            if (IsAscii(html)) textAsciiRefusals++;
            Console.WriteLine("  fallback page=" + Show(html));
            return;
        }
        texts++;
        string wanted = ManagedIdentifierRows(html);
        if (wanted != answer)
        {
            textDiffs++;
            failures.Add("PROD-DIFF ids managed=" + Show(wanted) + " native=" + Show(answer));
        }
    }

    public static void Run()
    {
        Console.WriteLine("NATIVE_VERSION=0x" + spanky_native_version().ToString("X8"));

        // ---------------------------------------------------------------- production
        string bcdOff = string.Join("\r\n", new[]
        {
            "Zavéš šablonu čtěte spouštějící systém Windows",
            "-------------------------------------------",
            "identifier              {current}",
            "device                  partition=C:",
            "path                    \\Windows\\system32\\winload.exe",
            "description             Windows 11",
            "locale                  {cs-cz}",
            "recoveryenabled         Yes",
            "osdevice                partition=C:",
            "systemroot              \\Windows",
            "resumeobject            {698d0f0f-c4a4-11eb-9c0c-e880887b0db4}",
            "hypervisorlaunchtype    Off",
            "",
        });
        string bcdAuto = bcdOff.Replace("hypervisorlaunchtype    Off", "hypervisorlaunchtype    Auto");
        string bcdAbsent = bcdOff.Replace("\r\nhypervisorlaunchtype    Off", string.Empty);
        string bcdAccessDenied = "Chyba: Access is denied. Zkontrolujte, že spouštíte tento příkaz s oprávněním správce.";

        Func<string, bool> timerRule = t => DynamicTick.IsMatch(t) || PlatformClock.IsMatch(t);
        Func<string, bool> transitionRule = Transition.IsMatch;

        CheckVerdict("hypervisor-off", bcdOff, t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", bcdAuto, t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", bcdAbsent, t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", bcdAccessDenied, t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", string.Empty, t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", bcdOff.Replace("\r\n", "\n"), t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "  hypervisorlaunchtype    off  ", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "hypervisorlaunchtype    off", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "hypervisorlaunchtype\toff\t", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "hypervisorlaunchtype Off extra", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "hypervisorlaunchtype\tdisabledynamictick Yes", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "HypervisorLaunchType    OFF", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        CheckVerdict("hypervisor-off", "useplatformclock Yes\r\nhypervisorlaunchtype Off", t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);

        CheckVerdict("bcd-timer", bcdAbsent, timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", bcdAbsent + "disabledynamictick    Yes\r\n", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", bcdAbsent + "disabledynamictick    No\r\n", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", bcdAbsent + "useplatformclock    True\r\n", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", bcdAbsent + "useplatformclock    Auto\r\n", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", "useplatformclock    False\r\ndisabledynamictick    No", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", "useplatformclock\tFalse", timerRule, spanky_read_bcd_timer_override);
        CheckVerdict("bcd-timer", "description useplatformclock Yes", timerRule, spanky_read_bcd_timer_override);

        string netshCz = string.Join("\r\n", new[]
        {
            "Přechodové stavy IPv6",
            "-------------------------",
            "install state : Zakázáno",
            "6to4          : disabled",
            "isatap        : stav : Vypnuto",
            "teredo        : enabled",
            "",
        });

        CheckVerdict("ipv6-transition", netshCz, transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "teredo  state : disabled\r\nisatap  state : enabled\r\n", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "teredo\r\ndisabled\r\n", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "privacy Extensions: temporary\r\nrandomize : enabled\r\n", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "interface loopback\r\nstatus : connected\r\n", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "6TO4   DISABLED", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "isatap  stav : Zakázáno", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "randomize 地址 disabled 😀", transitionRule, spanky_read_ipv6_transition_disabled);
        CheckVerdict("ipv6-transition", "privacy hidden network disabled", transitionRule, spanky_read_ipv6_transition_disabled);

        string[] cpus = new[]
        {
            "AMD Ryzen 7 5800X 8-Core Processor",
            "AMD Ryzen 5 5600G 6-Core Processor",
            "AMD Ryzen 9 7950X 16-Core Processor",
            "AMD Ryzen 7 7800X3D 8-Core Processor",
            "AMD Ryzen 9 9950X 16-Core Processor",
            "AMD Ryzen 9 9900X",
            "AMD Ryzen Threadripper PRO 5975WX 32-Cores",
            "AMD Ryzen 7 2700 Eight-Core Processor",
            "AMD Athlon(tm) II X2 250 Processor",
            "Intel(R) Core(TM) i5-8400 CPU @ 2.80GHz",
            "12th Gen Intel(R) Core(TM) i7-12700K",
            "13th Gen Intel(R) Core(TM) i5-1340P",
            "Intel(R) Core(TM) Ultra 7 155H",
            "Intel Core Ultra 7 155H",
            "Intel(R) Pentium(R) CPU G4560 @ 3.50GHz",
            "Intel(R) Xeon(R) Silver 4214R CPU @ 2.40GHz",
            "i7-14700K",
            "i3-12100",
            "i5-9600K",
            "VIA C3",
            "",
        };
        string[] vendors = new[] { "AMD", "Intel", "GenuineIntel", "authenticamd", "VIA", "" };
        foreach (string cpu in cpus)
            foreach (string vendor in vendors)
                CheckArchitecture(cpu, vendor);
        CheckArchitecture("AMD Ryzen 7 780à0X3D", "AMD");
        CheckArchitecture("AMD Ryzen 7 7800X3D", "amd");
        CheckArchitecture("Advanced Micro Devices, Inc. AMD Ryzen™ 7 5800X", "AMD");
        CheckArchitecture("AMD Ryzen 7 7800X3D 😀", "AMD");

        string pageSingle = "<a href=\"https://drive.google.com/file/d/1Ab-C_d9x/view?usp=sharing\">Driver</a>";
        string pageDupes = pageSingle + "<a href=\"https://DRIVE.GOOGLE.COM/FILE/D/1Ab-C_d9/view\">same</a>";
        string pageTwo = pageDupes + "<a href=\"https://drive.google.com/file/d/2Zw_9-1/view\">b</a>";

        CheckIdentifierRows(pageSingle);
        CheckIdentifierRows(pageDupes);
        CheckIdentifierRows(pageTwo);
        CheckIdentifierRows("https://drive.google.com/file/d/ nope");
        CheckIdentifierRows("<html>no links here</html>");
        CheckIdentifierRows("drive.google.com/file/d/abc%2Fdef rest");
        CheckIdentifierRows("DRIVE.GOOGLE.COM/FILE/D/" + new string('z', 400) + "|drive.google.com/file/d/q");
        CheckIdentifierRows("drive.google.com/file/d/1Abé/view");

        Console.WriteLine("PRODUCTION verdicts=" + verdicts + " texts=" + texts +
            " differences=" + (verdictDiffs + textDiffs) +
            " refusedVerdicts=" + verdictRefusals + " refusedTexts=" + textRefusals +
            " refusedAsciiVerdicts=" + verdictAsciiRefusals + " refusedAsciiTexts=" + textAsciiRefusals);

        verdicts = texts = verdictDiffs = textDiffs = verdictRefusals = textRefusals =
            verdictAsciiRefusals = textAsciiRefusals = 0;

        // ---------------------------------------------------------------- every unit
        AuditVerdicts("bcd-gap", unit => "hypervisorlaunchtype" + unit + "Off",
            t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        AuditVerdicts("bcd-leading-whitespace", unit => " " + unit + "hypervisorlaunchtype Off\n",
            t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        AuditVerdicts("bcd-trailing-whitespace", unit => "hypervisorlaunchtype Off" + unit + "\n",
            t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        AuditVerdicts("bcd-terminator", unit => "hypervisorlaunchtype Off" + unit + "resumeobject {x}",
            t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        AuditVerdicts("bcd-fold-name", unit => "hypervisorlaunchtyp" + unit + " Off",
            t => HyperOff.IsMatch(t), spanky_read_bcd_hypervisor_off);
        AuditVerdicts("bcd-timer-fold-value", unit => "disabledynamictick Y" + unit + "S",
            timerRule, spanky_read_bcd_timer_override);
        AuditVerdicts("ipv6-gap", unit => "teredo" + unit + "disabled",
            transitionRule, spanky_read_ipv6_transition_disabled);
        AuditVerdicts("ipv6-fold-czech", unit => "isatap zak" + unit + "z",
            transitionRule, spanky_read_ipv6_transition_disabled);

        AuditTexts("cpu-digit-hundreds", unit => "AMD Ryzen 7 7" + unit + "00",
            cpu => ManagedArchitecture(cpu, "AMD"), cpu => NativeArchitecture(cpu, "AMD"));
        AuditTexts("cpu-digit-tail", unit => "AMD Ryzen 7 78" + unit + "00",
            cpu => ManagedArchitecture(cpu, "AMD"), cpu => NativeArchitecture(cpu, "AMD"));
        AuditTexts("cpu-gap", unit => "Ryzen" + unit + "7 7800",
            cpu => ManagedArchitecture(cpu, "AMD"), cpu => NativeArchitecture(cpu, "AMD"));
        AuditTexts("intel-hybrid-family", unit => "Core i" + unit + "-12700K",
            cpu => ManagedArchitecture(cpu, "Intel"), cpu => NativeArchitecture(cpu, "Intel"));
        AuditTexts("intel-hybrid-tens", unit => "Core i7-1" + unit + "00K",
            cpu => ManagedArchitecture(cpu, "Intel"), cpu => NativeArchitecture(cpu, "Intel"));
        AuditTexts("drive-identifier-class", unit => "drive.google.com/file/d/x" + unit + "y/view",
            ManagedIdentifierRows, NativeIdentifierRows);
        AuditTexts("drive-prefix-fold", unit => "drive.google.com/file" + unit + "d/1Ab/view",
            ManagedIdentifierRows, NativeIdentifierRows);

        foreach (string line in auditLines) Console.WriteLine(line);
        Console.WriteLine("AUDIT verdicts=" + verdicts + " texts=" + texts +
            " differences=" + (verdictDiffs + textDiffs) +
            " refusedVerdicts=" + verdictRefusals + " refusedTexts=" + textRefusals +
            " refusedAsciiVerdicts=" + verdictAsciiRefusals + " refusedAsciiTexts=" + textAsciiRefusals);
        if (failures.Count != 0)
        {
            foreach (string failure in failures) Console.WriteLine(failure);
            Console.WriteLine("TOOL_OUTPUT_PARITY_FAILED " + failures.Count);
        }
        else
        {
            Console.WriteLine("TOOL_OUTPUT_PARITY_OK");
        }
    }
}
"@

$sw = [Diagnostics.Stopwatch]::StartNew()
[ToolOutputProbe]::Run()
$sw.Stop()
Write-Host ("PROBE_ELAPSED_MS=" + [Math]::Round($sw.Elapsed.TotalMilliseconds))
