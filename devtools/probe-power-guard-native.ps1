$ErrorActionPreference = 'Stop'

# Davka 105: tri brány power plan stráže odpovídá jádro.
#
# Která naplánovaná úloha patří této aplikaci (brána, která povoluje nahradit
# nebo smazat cizí úlohu), který řádek vlastního stavového logu stráže dokazuje
# dokončený běh, a zda hodnota BCD, o jejímž odstranění byl nástroj požádán,
# v read-backu pořád je.
#
# Jednotkou parity je jeden verdikt (a u vlastnictví úlohy i vracený GUID) nad
# týmiž texty. Nad týmiž vstupy běží:
#   Oracle  = managed pravidla přesně tak, jak stála před portem;
#   Wired   = produkční cesta (PowerPlanGuardService.IsSuccessfulGuardStatusLine,
#             PowerPlanGuardService.TryReadOwnedGuardTaskGuid přes XML a
#             RustNativeCore Try-read wrappery s nedotčeným managed fallbackem);
#   Export  = syrová C funkce jádra (1/0/-1, GUID do UTF-16 bufferu).
# Wrapper odmítá null a NUL uvnitř textu, jádro odmítá cestu skriptu mimo
# ASCII a prázdné jméno nastavení; každý takový vstup musí skončit u téhož
# verdiktu jako oracle, ne u nového.
#
# Sweepy (65 536 BMP jednotek na pozici): znak bezprostředně za jménem BCD
# nastavení a před ním, znak uvnitř razítka stavového řádku, znak na pozici
# písmene přepínače /D a znak mezi uvozeným skriptem a GUID. Na první pozici
# bylo původně podezření, že se tabulka regexu \s rozchází s char.IsWhiteSpace
# (U+2028, U+2029): sonda to vyvrátila -- \s je [\f\n\r\t\v\x85\p{Z}] a \p{Z}
# oba oddělovače řádků obsahuje, obě tabulky jsou týž množinový seznam.

$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = @(
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Release\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll",
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Debug\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll"
) | Where-Object { Test-Path $_ } |
    Sort-Object { (Get-Item $_).LastWriteTimeUtc } -Descending |
    Select-Object -First 1
if (-not $coreDll) { throw 'Neexistuje SpankyhoOptimizer.Core.dll.' }
if (-not (Test-Path $dllPath)) { throw "Neexistuje $dllPath" }

# Sonda nic nemění: nikam nezapisuje, jen volá C# a C funkce.
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class PowerGuardProbe
{
    public static string Core;

    private const string Dll = "__DLL__";
    // The gates this probe exercises arrived with this ABI; a newer core still
    // has to answer them the same way, so the floor is what matters and pinning
    // the exact number would only make the probe expire at the next export.
    private const uint ExpectedAbi = 0x000D4200;

    [DllImport(Dll, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint VersionExport();

    [DllImport(Dll, EntryPoint = "spanky_guard_exec_owned_guid_utf16", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ExecExport(
        string command, string trustedCmd, string arguments, string script,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 5)] char[] output,
        uint capacity);

    [DllImport(Dll, EntryPoint = "spanky_guard_status_line_is_successful", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int StatusExport(string line, string expectedGuid, int complete);

    [DllImport(Dll, EntryPoint = "spanky_bcd_setting_line_present", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int BcdExport(string output, string name);

    private static readonly StringBuilder Out = new();
    private static void Line(string text) { Out.AppendLine(text); }

    // ----- Oracles: managed pravidla presne tak, jak stala pred portem. -----

    private static readonly Regex SwitchesRule = new(
        @"\A[ \t]*/D[ \t]+/S[ \t]+/C[ \t]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex SuccessRule = new(
        @"\A\[[^\]\r\n]{1,100}\] OK guid=(?<guid>[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}) repaired=[0-9]{1,10} attempt=[1-3]\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex> BcdRules = new();

    private static bool ExecOracle(string command, string trustedCmd, string arguments, string script, out string guid)
    {
        guid = string.Empty;
        if (!string.Equals(command, trustedCmd, StringComparison.OrdinalIgnoreCase)) return false;
        var switches = SwitchesRule.Match(arguments);
        if (!switches.Success) return false;
        string execution = arguments[switches.Length..];
        bool outerQuote = execution.StartsWith("\"\"", StringComparison.Ordinal);
        if (outerQuote) execution = execution[1..];
        string needle = "\"" + script + "\"";
        if (!execution.StartsWith(needle, StringComparison.OrdinalIgnoreCase)) return false;
        string remainder = execution[needle.Length..];
        if (remainder.Length < 2 || remainder[0] is not (' ' or '\t')) return false;
        remainder = remainder.Trim();
        if (outerQuote)
        {
            if (!remainder.EndsWith('"')) return false;
            remainder = remainder[..^1].TrimEnd();
        }
        if (remainder.Length == 0 || remainder.IndexOfAny(
                new[] { '\r', '\n', '&', '|', '<', '>', '^', '%', '!', '"' }) >= 0) return false;
        var parts = remainder.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 11 || !Guid.TryParseExact(parts[0], "D", out var parsed)) return false;
        if (parts.Skip(1).Any(part => part.Length == 0 ||
            part.Any(ch => !((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F')))))
            return false;
        guid = parsed.ToString("D");
        return true;
    }

    private static bool StatusOracle(string line, bool complete, string expectedGuid)
    {
        if (!complete || string.IsNullOrWhiteSpace(line) ||
            !Guid.TryParseExact(expectedGuid, "D", out var expected) ||
            expected == Guid.Empty)
            return false;
        var match = SuccessRule.Match(line);
        return match.Success &&
               Guid.TryParseExact(match.Groups["guid"].Value, "D", out var reported) &&
               expected == reported;
    }

    private static bool BcdOracle(string output, string name)
    {
        if (!BcdRules.TryGetValue(name, out var rule))
        {
            rule = new Regex(@"(?im)^\s*" + Regex.Escape(name) + @"\s+", RegexOptions.Compiled);
            BcdRules[name] = rule;
        }
        return rule.IsMatch(output);
    }

    // ----- Bookkeeping. -----

    private sealed class Tally
    {
        public int Compared, Diff, DeclinedExport, DeclinedFacade, NullSkips;
        public readonly List<string> Notes = new();
    }

    private static string LastInput = "";

    private static void Diff(Tally t, string kind, string label, string input, string oracle, string raw, string wired)
    {
        t.Diff++;
        if (t.Notes.Count < 8)
            t.Notes.Add($"{kind} DIFF {label} vstup={Show(input)} oracle={oracle} export={raw} wired={wired}");
    }

    private static string Show(string s)
    {
        if (s is null) return "<null>";
        var b = new StringBuilder();
        foreach (char c in s.Take(96))
            b.Append(char.IsControl(c) ? $"\\u{(int)c:X4}" : c);
        if (s.Length > 96) b.Append("…");
        return b.ToString();
    }

    private static string Pair(bool owned, string guid) => owned ? "ANO/" + guid : "NE";

    private static void Section(string name, Action body)
    {
        try { body(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"SEKCE {name}: {ex.GetType().Name}: {ex.Message} naposled={Show(LastInput)}", ex);
        }
    }

    private static void Report(string name, Tally t, int corpusSize)
    {
        Line($"{name} srovnano={t.Compared} korpus={corpusSize} diffs={t.Diff} export_-1={t.DeclinedExport} wrapper_odmitl={t.DeclinedFacade} nul_vynechano={t.NullSkips}");
        foreach (string note in t.Notes) Line("  " + note);
    }

    // Reflection handles on the production crossing points.
    private static Assembly _core;
    private static MethodInfo _execFacade, _statusFacade, _bcdFacade;
    private static MethodInfo _statusWired, _execXmlWired;
    private static string _script, _cmd;

    private static (bool Answered, bool Owned, string Guid) AskExec(string command, string arguments, string script)
    {
        object[] a = { command, _cmd, arguments, script, false, null };
        bool answered = (bool)_execFacade.Invoke(null, a);
        return (answered, answered && (bool)a[4], answered ? (string)a[5] : null);
    }

    private static (bool Answered, bool Value) AskStatus(string line, string expected, bool complete)
    {
        object[] a = { line, expected, complete, false };
        bool answered = (bool)_statusFacade.Invoke(null, a);
        return (answered, answered && (bool)a[3]);
    }

    private static (bool Answered, bool Value) AskBcd(string output, string name)
    {
        object[] a = { output, name, false };
        bool answered = (bool)_bcdFacade.Invoke(null, a);
        return (answered, answered && (bool)a[2]);
    }

    public static string Run()
    {
        uint abi = VersionExport();
        Line("ABI 0x" + abi.ToString("X8"));
        if (abi < ExpectedAbi)
            throw new InvalidOperationException($"Ocekavano ABI aspon 0x{ExpectedAbi:X8}, jadro dava 0x{abi:X8}");

        _core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type facade = _core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        _execFacade = facade.GetMethod("TryReadGuardExecOwnership", All)
            ?? throw new InvalidOperationException("TryReadGuardExecOwnership chybi");
        _statusFacade = facade.GetMethod("TryReadGuardStatusLineIsSuccessful", All)
            ?? throw new InvalidOperationException("TryReadGuardStatusLineIsSuccessful chybi");
        _bcdFacade = facade.GetMethod("TryReadBcdSettingLinePresent", All)
            ?? throw new InvalidOperationException("TryReadBcdSettingLinePresent chybi");
        Type guard = _core.GetType("SpankyhoOptimizer.Services.PowerPlanGuardService", true);
        _statusWired = guard.GetMethod("IsSuccessfulGuardStatusLine", All)
            ?? throw new InvalidOperationException("IsSuccessfulGuardStatusLine chybi");
        _execXmlWired = guard.GetMethod("TryReadOwnedGuardTaskGuid", All)
            ?? throw new InvalidOperationException("TryReadOwnedGuardTaskGuid chybi");
        _script = (string)guard.GetProperty("GuardScriptPath", All).GetValue(null);
        _cmd = System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Line("WIRED IsSuccessfulGuardStatusLine / TryReadOwnedGuardTaskGuid(XML) / 3x facade Try");
        Line("SKRIPT " + Show(_script));

        const string GUID = "12345678-1234-5678-1234-567812345678";
        const string TAIL = "16 00000010 5 00000005 30 0000001e 70 00000046 5000 00001388";

        string Owned(string guid, string tail = TAIL) => "/D /S /C \"\"" + _script + "\" " + guid + " " + tail + "\"";

        // ---------- E1: vlastnictvi akce Exec ----------
        var e1 = new Tally();
        var e1Cases = new List<(string Label, string Command, string Arguments, string Script)>
        {
            ("produkcn-i tvar", _cmd, Owned(GUID), _script),
            ("velka pismena v prepinaci", _cmd, Owned(GUID).Replace("/D /S /C", "/d /s /c"), _script),
            ("tabulatory mezi prepinaci", _cmd, "/D\t/S\t/C\t" + Owned(GUID)["/D /S /C ".Length..], _script),
            ("jedna uvodni uvozovka", _cmd, "/D /S /C \"" + _script + "\" " + GUID + "\"", _script),
            ("skript bez uvozovek", _cmd, "/D /S /C " + _script + " " + GUID, _script),
            ("cizi skript", _cmd, "/D /S /C \"\"C:\\other\\guard.cmd\" " + GUID + "\"", _script),
            ("renameovany skript", _cmd, "/D /S /C \"\"" + _script.Replace("power-plan-guard", "power-plan-guardx") + "\" " + GUID + "\"", _script),
            ("skript velkymi pismeny", _cmd, "/D /S /C \"\"" + _script.ToUpperInvariant() + "\" " + GUID + "\"", _script),
            ("druhy prikaz v payloadu", _cmd, "/D /S /C \"\"" + _script + "\" " + GUID + " 16\" & del x\"", _script),
            ("redirect", _cmd, "/D /S /C \"\"" + _script + "\" " + GUID + " 16 > log.txt\"", _script),
            ("env expanze", _cmd, "/D /S /C \"\"" + _script + "\" %GUID% 16\"", _script),
            ("bez parametru", _cmd, "/D /S /C \"\"" + _script + "\" \"", _script),
            ("jen mezera za skriptem", _cmd, "/D /S /C \"\"" + _script + "\" \"", _script),
            ("mimo ASCII v ceste skriptu", _cmd, Owned(GUID), _script.Replace("ProgramData", "Program\u00a0Data")),
            ("mimo ASCII v payloadu", _cmd, "/D /S /C \"\"" + _script + "\"\u010c " + GUID + "\"", _script),
            ("GUID velkymi pismeny", _cmd, Owned(GUID.ToUpperInvariant()), _script),
            ("GUID v zavorkach", _cmd, Owned("{" + GUID + "}"), _script),
            ("guid bez oddelovniku", _cmd, Owned(GUID.Replace("-", "")), _script),
            ("prazdny guid", _cmd, Owned("00000000-0000-0000-0000-000000000000"), _script),
            ("dvanact parametru", _cmd, Owned(GUID, TAIL + " 1"), _script),
            ("jedenact parametru", _cmd, Owned(GUID, TAIL + " 0"), _script),
            ("nic hex scalar", _cmd, Owned(GUID, "16 00000010 volne"), _script),
            ("cislo s lomitkem", _cmd, Owned(GUID, "16/0"), _script),
            ("prazdny arguments", _cmd, "", _script),
            ("jen prepinace", _cmd, "/D /S /C ", _script),
            ("command velkymi pismeny", _cmd.ToUpperInvariant(), Owned(GUID), _script),
            ("command v uvozovkach", "\"" + _cmd + "\"", Owned(GUID), _script),
            ("cizi command", "C:\\WINDOWS\\system32\\cmd.exe.bak", Owned(GUID), _script),
            ("power shell misto cmd", "C:\\WINDOWS\\System32\\WindowsPowerShell\\v1.0\\powershell.exe", Owned(GUID), _script),
            ("GUID na treti pozici", _cmd, "/D /S /C \"\"" + _script + "\" 16 " + GUID + "\"", _script),
            ("\u00a0 za skriptem pred guid", _cmd, "/D /S /C \"\"" + _script + "\"\u00a0" + GUID + "\"", _script),
            ("\u00a0 na konci payloadu", _cmd, "/D /S /C \"\"" + _script + "\" " + GUID + "\u00a0\"", _script),
            ("CR uvnitr payloadu", _cmd, "/D /S /C \"\"" + _script + "\" " + GUID + "\r16\"", _script),
            ("samotny surrogat v ceste", _cmd, "/D /S /C \"\"" + _script + "\uD800\" " + GUID + "\"", _script),
            ("nul v payloadu", _cmd, "/D /S /C \"\"" + _script + "\" \0" + GUID, _script),
            ("dlouhy payload", _cmd, Owned(GUID) + new string('x', 40000), _script),
        };
        Section("E1", delegate
        {
            foreach (var c in e1Cases)
            {
                LastInput = c.Arguments;
                bool oracleOwned = ExecOracle(c.Command, _cmd, c.Arguments, c.Script, out string oracleGuid);
                string oracle = Pair(oracleOwned, oracleGuid);

                string rawText = null;
                if (c.Arguments.Contains('\0') || c.Command.Contains('\0') || c.Script.Contains('\0'))
                {
                    e1.NullSkips++;
                }
                else
                {
                    char[] buffer = new char[37];
                    int raw = ExecExport(c.Command, _cmd, c.Arguments, c.Script, buffer, (uint)buffer.Length);
                    if (raw < 0) e1.DeclinedExport++;
                    else rawText = Pair(raw == 1, new string(buffer, 0, 36));
                }

                var ask = AskExec(c.Command, c.Arguments, c.Script);
                string wired = ask.Answered ? Pair(ask.Owned, ask.Guid) : null;
                if (!ask.Answered) e1.DeclinedFacade++;
                // Produkční cesta s odmítnutím musí dopadnout jako oracle.
                string finalAnswer = ask.Answered ? wired : oracle;
                if (wired != null && wired != oracle)
                    Diff(e1, "E1-FACADE", c.Label, c.Arguments, oracle, rawText, wired);
                if (finalAnswer != oracle)
                    Diff(e1, "E1-PROD", c.Label, c.Arguments, oracle, rawText, finalAnswer);
                e1.Compared++;
                if (rawText != null && rawText != oracle)
                    Diff(e1, "E1-EXPORT", c.Label, c.Arguments, oracle, rawText, wired);
            }
        });
        Report("E1", e1, e1Cases.Count);

        // Sweep: BMP jednotka na pozici prepinace /D a mezi skriptem a GUID.
        var e1Sweep = new Tally();
        Section("E1-SWEEP", delegate
        {
            string[] shapes = { "/{0} /S /C \"\"" + _script + "\" " + GUID + "\"",
                                "/D /S /C \"\"" + _script + "\"{0}" + GUID + "\"" };
            for (int u = 0; u <= 0xFFFF; u++)
            {
                char unit = (char)u;
                for (int s = 0; s < shapes.Length; s++)
                {
                    string arguments = shapes[s].Replace("{0}", unit.ToString());
                    LastInput = arguments;
                    bool oracleOwned = ExecOracle(_cmd, _cmd, arguments, _script, out string oracleGuid);
                    string oracle = Pair(oracleOwned, oracleGuid);
                    if (unit == '\0') { e1Sweep.NullSkips++; continue; }
                    char[] buffer = new char[37];
                    int raw = ExecExport(_cmd, _cmd, arguments, _script, buffer, (uint)buffer.Length);
                    if (raw >= 0 && Pair(raw == 1, new string(buffer, 0, 36)) != oracle)
                        Diff(e1Sweep, "E1-SWEEP", $"tvar{s} u={u}", arguments, oracle, raw.ToString(), null);
                    e1Sweep.Compared++;
                }
            }
            Line($"E1_SWEEP jednotek=65536 tvaru=2 srovnano={e1Sweep.Compared} bez_rozdilu={e1Sweep.Diff == 0}");
        });

        // ---------- XML konce do konce ----------
        var xmlTally = new Tally();
        Section("E1-XML", delegate
        {
            string TaskXml(string command, string arguments) =>
                "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Description>\"" + GUID + "\"</Description></RegistrationInfo>" +
                "<Triggers/><Principals><Principal id=\"Author\"><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy></Settings>" +
                "<Actions Context=\"Authorizations\"><Exec><Command>" + Escape(command) +
                "</Command><Arguments>" + Escape(arguments) + "</Arguments></Exec></Actions></Task>";

            foreach (var fixture in new[]
            {
                (TaskXml(_cmd, Owned(GUID)), true, GUID),
                (TaskXml(_cmd.ToUpperInvariant(), Owned(GUID)), true, GUID),
                (TaskXml("C:\\other\\cmd.exe", Owned(GUID)), false, ""),
                (TaskXml(_cmd, "/D /S /C \"\"" + _script + "\" " + GUID + " & del x\""), false, ""),
                (TaskXml(_cmd, "/C \"" + _script + "\" " + GUID), false, ""),
                (TaskXml(_cmd, Owned(GUID.ToUpperInvariant())), true, GUID),
                (TaskXml(_cmd, Owned("00000000-0000-0000-0000-000000000000")), true, "00000000-0000-0000-0000-000000000000"),
            })
            {
                LastInput = fixture.Item1;
                object[] a = { fixture.Item1, string.Empty };
                bool owned = (bool)_execXmlWired.Invoke(null, a);
                string guid = (string)a[1];
                xmlTally.Compared++;
                if (owned != fixture.Item2 || guid != fixture.Item3)
                    Diff(xmlTally, "E1-XML", "uloha", fixture.Item1,
                        Pair(fixture.Item2, fixture.Item3), Pair(owned, guid), Pair(owned, guid));
            }
        });
        Report("E1-XML", xmlTally, 7);

        // ---------- E2: stavovy radek straze ----------
        var e2 = new Tally();
        string StampOk(string guid, string repaired = "2", string attempt = "1") =>
            "[24.11.2026 07:00:00] OK guid=" + guid + " repaired=" + repaired + " attempt=" + attempt;
        var e2Cases = new List<(string Label, string Line, bool Complete, string Expected)>
        {
            ("shoda", StampOk(GUID), true, GUID),
            ("ocekavani velkymi pismeny", StampOk(GUID), true, GUID.ToUpperInvariant()),
            ("hlaskeny guid v radku", StampOk(GUID.ToUpperInvariant()), true, GUID),
            ("nekompletni zaznam", StampOk(GUID), false, GUID),
            ("jiny guid", StampOk("11111111-2222-3333-4444-555555555555"), true, GUID),
            ("prazdny ocekavany", StampOk(GUID), true, "00000000-0000-0000-0000-000000000000"),
            ("neocekavatelny tvar ocekavani", StampOk(GUID), true, "{" + GUID + "}"),
            ("prazdny radek", "", true, GUID),
            ("jen bile znaky", "\u00a0\u2028", true, GUID),
            ("razitko bez zavorek", "x] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("chybejici OK", "[x] NO guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("velke OK", "[x] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("male ok", "[x] ok guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("repaired bez cifer", StampOk(GUID, "", "1"), true, GUID),
            ("repaired jedenact cifer", StampOk(GUID, "12345678901", "1"), true, GUID),
            ("repaired deset cifer", StampOk(GUID, "1234567890", "1"), true, GUID),
            ("attempt 0", StampOk(GUID, "2", "0"), true, GUID),
            ("attempt 4", StampOk(GUID, "2", "4"), true, GUID),
            ("mezera na konci", StampOk(GUID) + " ", true, GUID),
            ("text navic", StampOk(GUID) + " extra", true, GUID),
            ("text na zacatku", " " + StampOk(GUID), true, GUID),
            ("CR uvnitr razitka", "[24.11.2026\r07:00] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("LF uvnitr razitka", "[24.11.2026\n07:00] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("druhy guid v radku", StampOk(GUID) + " guid=" + GUID, true, GUID),
            ("diakritika v razitku", "[" + (char)0x016F + " " + (char)0x011B + "] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
            ("surrogat v razitku", "[" + (char)0xD83D + (char)0xDE00 + "] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID),
        };
        for (int n = 96; n <= 105; n++)
            e2Cases.Add(($"razitko {n} znaku", "[" + new string('a', n) + "] OK guid=" + GUID + " repaired=1 attempt=1", true, GUID));
        Section("E2", delegate
        {
            foreach (var c in e2Cases)
            {
                LastInput = c.Line;
                bool oracle = StatusOracle(c.Line, c.Complete, c.Expected);
                string rawText = null;
                if (c.Line.Contains('\0') || c.Expected.Contains('\0'))
                {
                    e2.NullSkips++;
                }
                else
                {
                    int raw = StatusExport(c.Line, c.Expected, c.Complete ? 1 : 0);
                    if (raw < 0) e2.DeclinedExport++;
                    else rawText = raw != 0 ? "ANO" : "NE";
                }
                var ask = AskStatus(c.Line, c.Expected, c.Complete);
                if (!ask.Answered) e2.DeclinedFacade++;
                object[] prod = { c.Line, c.Complete, c.Expected };
                bool wired = (bool)_statusWired.Invoke(null, prod);
                if (rawText != null && (rawText == "ANO") != oracle)
                    Diff(e2, "E2-EXPORT", c.Label, c.Line, oracle ? "ANO" : "NE", rawText, wired ? "ANO" : "NE");
                if (wired != oracle)
                    Diff(e2, "E2-PROD", c.Label, c.Line, oracle ? "ANO" : "NE", rawText, wired ? "ANO" : "NE");
                e2.Compared++;
            }
        });
        Report("E2", e2, e2Cases.Count);

        var e2Sweep = new Tally();
        Section("E2-SWEEP", delegate
        {
            for (int u = 0; u <= 0xFFFF; u++)
            {
                char unit = (char)u;
                string line = "[" + unit + "] OK guid=" + GUID + " repaired=1 attempt=1";
                LastInput = line;
                if (unit == '\0') { e2Sweep.NullSkips++; continue; }
                bool oracle = StatusOracle(line, true, GUID);
                int raw = StatusExport(line, GUID, 1);
                e2Sweep.Compared++;
                if (raw >= 0 && (raw != 0) != oracle)
                    Diff(e2Sweep, "E2-SWEEP", $"u={u}", line, oracle ? "ANO" : "NE", raw.ToString(), null);
            }
            Line($"E2_SWEEP jednotek=65536 srovnano={e2Sweep.Compared} bez_rozdilu={e2Sweep.Diff == 0}");
        });

        // ---------- E3: BCD read-back ----------
        var e3 = new Tally();
        var names = new[] { "disabledynamictick", "useplatformclock", "DisabledynamicTick" };
        var bodies = new[]
        {
            "{bootmgr}\r\nidentifier {bootmgr}\r\ndescription Windows Boot Manager\r\n",
            "{current}\r\nidentifier {current}\r\ndisabledynamictick   Yes\r\nuseplatformclock   Yes\r\n",
            "useplatformclock No\r\n",
            "  disabledynamictick\tYes\r\n",
            "\tdisabledynamictick Yes",
            "disabledynamictick",
            "disabledynamictick ",
            "disabledynamictick\r\n",
            "disabledynamictick\u00a0Yes\r\n",
            "disabledynamictick\u2028Yes\r\n",
            "disabledynamictick\u205FYes\r\n",
            "disabledynamictick\u3000Yes\r\n",
            "popis disabledynamictick Yes\r\n",
            "\u010cesky disabledynamictick Yes\r\n",
            "\r\ndisabledynamictick Yes\r\n",
            "\ndisabledynamictick Yes\r\n",
            "x\r\n useplatformclock\t\tYes\r\n",
            "identifier {current}\r\n",
            "",
            " ",
            "DESCRIPTION disabledynamictick No",
            "disabledynamictickX Yes",
            "Xdisabledynamictick Yes",
            "disabledynamictickX\r\n",
            "disabledynamictick\uD800Yes\r\n",
            "disabledynamictick\u0085Yes\r\n",
            "disabledynamictick\u000BYes\r\n",
            "disabledynamictick\u200BYes\r\n",
        };
        Section("E3", delegate
        {
            foreach (string name in names)
                foreach (string body in bodies)
                {
                    LastInput = body;
                    bool oracle = BcdOracle(body, name);
                    string rawText = null;
                    if (body.Contains('\0') || name.Contains('\0')) { e3.NullSkips++; }
                    else
                    {
                        int raw = BcdExport(body, name);
                        if (raw < 0) e3.DeclinedExport++;
                        else rawText = raw != 0 ? "ANO" : "NE";
                    }
                    var ask = AskBcd(body, name);
                    if (!ask.Answered) e3.DeclinedFacade++;
                    string finalAnswer = ask.Answered ? (ask.Value ? "ANO" : "NE") : (oracle ? "ANO" : "NE");
                    e3.Compared++;
                    if (rawText != null && rawText != (oracle ? "ANO" : "NE"))
                        Diff(e3, "E3-EXPORT", name, body, oracle ? "ANO" : "NE", rawText, finalAnswer);
                    if (finalAnswer != (oracle ? "ANO" : "NE"))
                        Diff(e3, "E3-PROD", name, body, oracle ? "ANO" : "NE", rawText, finalAnswer);
                }
        });
        Report("E3", e3, names.Length * bodies.Length);

        var e3Sweep = new Tally();
        Section("E3-SWEEP", delegate
        {
            for (int u = 0; u <= 0xFFFF; u++)
            {
                char unit = (char)u;
                if (unit == '\0') { e3Sweep.NullSkips++; continue; }
                foreach (string shape in new[] { "x\r\n  disabledynamictick{0}Yes\r\n", "x\r\n{0}disabledynamictick Yes\r\n" })
                {
                    string body = shape.Replace("{0}", unit.ToString());
                    LastInput = body;
                    bool oracle = BcdOracle(body, "disabledynamictick");
                    int raw = BcdExport(body, "disabledynamictick");
                    e3Sweep.Compared++;
                    if (raw >= 0 && (raw != 0) != oracle)
                        Diff(e3Sweep, "E3-SWEEP", $"tvar {shape} u={u}", body, oracle ? "ANO" : "NE", raw.ToString(), null);
                }
            }
            Line($"E3_SWEEP jednotek=65536 tvaru=2 srovnano={e3Sweep.Compared} bez_rozdilu={e3Sweep.Diff == 0}");
        });

        // Cas jen jako doklad, ze sonda neslevila; prenos textu neni duvod portu.
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++) StatusOracle(StampOk(GUID), true, GUID);
        long oracleMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var probeBuffer = new char[37];
        for (int i = 0; i < 2000; i++) ExecExport(_cmd, _cmd, Owned(GUID), _script, probeBuffer, 37);
        long exportMs = sw.ElapsedMilliseconds;
        sw.Restart();
        for (int i = 0; i < 2000; i++) AskStatus(StampOk(GUID), GUID, true);
        long facadeMs = sw.ElapsedMilliseconds;
        Line($"TIMING oracle={oracleMs}ms export={exportMs}ms facade={facadeMs}ms (2000 volani)");

        int total = e1.Diff + e1Sweep.Diff + xmlTally.Diff + e2.Diff + e2Sweep.Diff + e3.Diff + e3Sweep.Diff;
        Line("TOTAL_DIFFERENCES " + total);
        return Out.ToString();
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
'@

$compiled = $source.Replace('__DLL__', $dllPath.Replace('\', '\\'))
Add-Type -TypeDefinition $compiled -Language CSharp -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null
[PowerGuardProbe]::Core = $coreDll

$output = [PowerGuardProbe]::Run()
Write-Output $output

$markers = @(
    'ABI 0x[0-9A-F]{8}',
    'WIRED IsSuccessfulGuardStatusLine',
    'E1 srovnano=\d+ korpus=\d+ diffs=0',
    'E1-XML srovnano=7 korpus=7 diffs=0',
    'E1_SWEEP jednotek=65536 tvaru=2 srovnano=\d+ bez_rozdilu=True',
    'E2 srovnano=\d+ korpus=\d+ diffs=0',
    'E2_SWEEP jednotek=65536 srovnano=\d+ bez_rozdilu=True',
    'E3 srovnano=\d+ korpus=\d+ diffs=0',
    'E3_SWEEP jednotek=65536 tvaru=2 srovnano=\d+ bez_rozdilu=True',
    'TOTAL_DIFFERENCES 0'
)
foreach ($marker in $markers) {
    if ($output -notmatch $marker) {
        throw "Sonda neohlásila '$marker'"
    }
}
if ($output -match '  DIFF ') { throw 'Sonda našla rozdil.' }
Write-Output 'PROBE_POWER_GUARD_OK'
