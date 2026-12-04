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
#   Oracle  = managed pravidla přesně tak, jak stojí v produkci;
#   Wired   = produkční cesta (PowerPlanGuardService.IsSuccessfulGuardStatusLine,
#             PowerPlanGuardService.TryReadOwnedGuardTaskGuid přes XML a
#             RustNativeCore Try-read wrappery s nedotčeným managed fallbackem);
#   Export  = syrová C funkce jádra (1/0/-1, GUID do UTF-16 bufferu).
# Wrapper odmítá null a NUL uvnitř textu, jádro odmítá text přepínače mimo ASCII
# a prázdné jméno nastavení; každý takový vstup musí skončit u téhož verdiktu
# jako oracle, ne u nového.
#
# Dávka 197: akcí úlohy je nainstalovaný RuntimeHost s přepínačem
# --power-plan-guard, ne stažený .cmd volaný přes cmd.exe. <Command> je
# důvěryhodná cesta hosta a <Arguments> přepínač plus šest hodnot (GUID a pět
# decimálních profilových čísel). Pravidlo je proto jednodušší a přesnější:
# žádná vnější uvozovka, žádný druhý příkaz, žádná hex duplicatura hodnot.
#
# Sweepy (65 536 BMP jednotek na pozici): znak bezprostředně za jménem BCD
# nastavení a před ním, znak uvnitř razítka stavového řádku, znak uvnitř jména
# přepínače a znak mezi přepínačem a GUID. Na první pozici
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
        string command, string trustedHost, string arguments, string flag,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 5)] char[] output,
        uint capacity);

    [DllImport(Dll, EntryPoint = "spanky_guard_legacy_cmd_owned_guid_utf16", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int LegacyExport(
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

    // The production ownership rule, spelled the way PowerPlanGuardService
    // compiles it: the guard switch opens the argument run and at least one
    // ASCII space separates it from the values. Case sensitive on purpose --
    // only the spelling the application emits may win the right to replace a task.
    private static readonly Regex FlagRule = new(
        @"\A[ \t]*--power-plan-guard(?:[ \t]|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SuccessRule = new(
        @"\A\[[^\]\r\n]{1,100}\] OK guid=(?<guid>[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}) repaired=[0-9]{1,10} attempt=[1-3]\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex> BcdRules = new();

    // Mirrors TryReadOwnedGuardTaskGuid's managed fallback exactly: trusted host
    // path, the switch, then one GUID and exactly five decimal profile values.
    // The switch text is the production constant, so a row that hands the core a
    // different `flag` argument only proves the core declines it.
    private static bool ExecOracle(string command, string trustedHost, string arguments, out string guid)
    {
        guid = string.Empty;
        if (!string.Equals(command, trustedHost, StringComparison.OrdinalIgnoreCase)) return false;
        var switches = FlagRule.Match(arguments);
        if (!switches.Success) return false;
        string remainder = arguments[switches.Length..].Trim();
        if (remainder.Length == 0 || remainder.IndexOfAny(
                new[] { '\r', '\n', '&', '|', '<', '>', '^', '%', '!', '"' }) >= 0) return false;
        var parts = remainder.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 6 || !Guid.TryParseExact(parts[0], "D", out var parsed)) return false;
        if (parts.Skip(1).Any(part => part.Length == 0 ||
            part.Any(ch => ch < '0' || ch > '9'))) return false;
        guid = parsed.ToString("D");
        return true;
    }

    // Mirrors TryReadLegacyGuardTaskGuid's managed fallback exactly, which is the
    // rule the retired generator's task satisfied: cmd.exe, the fixed switch run,
    // our script as the first thing the shell runs, then one GUID and at most ten
    // decimal/hexagonal scalars. Case folded, because cmd.exe accepts /d.
    private static readonly Regex LegacySwitchRule = new(
        @"\A[ \t]*/D[ \t]+/S[ \t]+/C[ \t]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool LegacyOracle(string command, string arguments, string script, out string guid)
    {
        guid = string.Empty;
        if (!string.Equals(command, _legacyCmd, StringComparison.OrdinalIgnoreCase)) return false;
        var switches = LegacySwitchRule.Match(arguments);
        if (!switches.Success) return false;
        string execution = arguments[switches.Length..];
        bool outerQuote = execution.StartsWith("\"\"", StringComparison.Ordinal);
        if (outerQuote) execution = execution[1..];
        string quoted = "\"" + script + "\"";
        if (!execution.StartsWith(quoted, StringComparison.OrdinalIgnoreCase)) return false;
        string remainder = execution[quoted.Length..];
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
    private static MethodInfo _legacyFacade, _legacyXmlWired, _migratableWired;
    private static string _flag, _host, _legacyCmd, _legacyScript;

    private static (bool Answered, bool Owned, string Guid) AskExec(string command, string arguments, string flag)
    {
        object[] a = { command, _host, arguments, flag, false, null };
        bool answered = (bool)_execFacade.Invoke(null, a);
        return (answered, answered && (bool)a[4], answered ? (string)a[5] : null);
    }

    private static (bool Answered, bool Owned, string Guid) AskLegacy(
        string command, string arguments, string script)
    {
        object[] a = { command, _legacyCmd, arguments, script, false, null };
        bool answered = (bool)_legacyFacade.Invoke(null, a);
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
        _flag = (string)guard.GetField("GuardHostFlag", All).GetValue(null);
        _host = (string)guard.GetMethod("GuardHostPath", All).Invoke(null, null)
            ?? throw new InvalidOperationException("GuardHostPath vraci null; sonda potrebuje duveryhodnou cestu hosta.");
        _legacyCmd = System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe");
        // The migration gate must exist on both sides, or the probe would compare
        // an oracle against nothing.
        _legacyFacade = facade.GetMethod("TryReadLegacyGuardExecOwnership", All)
            ?? throw new InvalidOperationException("TryReadLegacyGuardExecOwnership chybi");
        _legacyXmlWired = guard.GetMethod("TryReadLegacyGuardTaskGuid", All)
            ?? throw new InvalidOperationException("TryReadLegacyGuardTaskGuid chybi");
        _migratableWired = guard.GetMethod("IsGuardTaskMigratable", All)
            ?? throw new InvalidOperationException("IsGuardTaskMigratable chybi");
        _legacyScript = (string)guard.GetProperty("LegacyGuardScriptPath", All).GetValue(null)
            ?? throw new InvalidOperationException("LegacyGuardScriptPath vraci null.");
        Line("MIGRACE IsGuardTaskMigratable / TryReadLegacyGuardTaskGuid(XML) / TryReadLegacyGuardExecOwnership");
        Line("LEGACY_SCRIPT " + Show(_legacyScript));
        // The oracle hardcodes the production pattern, so it is only an oracle
        // while the production constant still spells the switch this way.
        if (_flag != "--power-plan-guard")
            throw new InvalidOperationException("Ocekan prepinac --power-plan-guard, produkce maze " + Show(_flag));
        Line("WIRED IsSuccessfulGuardStatusLine / TryReadOwnedGuardTaskGuid(XML) / 3x facade Try");
        Line("HOST " + Show(_host));

        const string GUID = "12345678-1234-5678-1234-567812345678";
        // The guard's own contract: one GUID and five decimal profile values.
        const string TAIL = "16 5 10 8 20";
        // What the retired CMD task carried, kept as a negative fixture only.
        const string LEGACY_SCRIPT = "C:\\ProgramData\\SpankyhoOptimizer\\power-plan-guard.cmd";

        string Owned(string guid, string tail = TAIL) => _flag + " " + guid + " " + tail;
        string Retired(string guid) => "/D /S /C \"\"" + LEGACY_SCRIPT + "\" " + guid +
            " 16 00000010 5 00000005 30 0000001e 70 00000046 5000 00001388";

        // ---------- E1: vlastnictvi akce Exec ----------
        var e1 = new Tally();
        var e1Cases = new List<(string Label, string Command, string Arguments, string Flag)>
        {
            ("produkcn-i tvar", _host, Owned(GUID), _flag),
            ("prepinac velkymi pismeny v arguments", _host, Owned(GUID).Replace(_flag, _flag.ToUpperInvariant()), _flag),
            ("prepinac o jednu pomlicku delsi", _host, "---power-plan-guard " + GUID + " " + TAIL, _flag),
            ("tabulatory mezi hodnotami", _host, Owned(GUID).Replace(" ", "\t"), _flag),
            ("vodici mezery pred prepinacem", _host, "  " + Owned(GUID), _flag),
            ("prepinac jako predpona jineho rezimu", _host, _flag + "-x " + GUID + " " + TAIL, _flag),
            ("bez oddelovaci mezery za prepinacem", _host, _flag + GUID + " " + TAIL, _flag),
            ("prepinac bez parametru", _host, _flag, _flag),
            ("prepinac a jen mezera", _host, _flag + " ", _flag),
            ("jiny rezim pred prepinacem", _host, "--startup-probe " + Owned(GUID), _flag),
            ("command velkymi pismeny", _host.ToUpperInvariant(), Owned(GUID), _flag),
            ("command v uvozovkach", "\"" + _host + "\"", Owned(GUID), _flag),
            ("cizi command", "C:\\Program Files\\Other Vendor\\OtherHost.exe", Owned(GUID), _flag),
            ("cmd misto hosta", _legacyCmd, Owned(GUID), _flag),
            ("retired cmd tvar akce", _legacyCmd, Retired(GUID), _flag),
            ("druhy prikaz v payloadu", _host, Owned(GUID) + " & del x", _flag),
            ("redirect", _host, Owned(GUID, TAIL + " > log.txt"), _flag),
            ("env expanze", _host, _flag + " %" + GUID + "% " + TAIL, _flag),
            ("uvozovka v payloadu", _host, _flag + " \"" + GUID + "\" " + TAIL, _flag),
            ("sedm hodnot", _host, Owned(GUID, TAIL + " 1"), _flag),
            ("pet hodnot", _host, Owned(GUID, "16 5 10 8"), _flag),
            ("nula jako hodnota", _host, Owned("00000000-0000-0000-0000-000000000000", "0 0 0 0 0"), _flag),
            ("nic hex scalar", _host, Owned(GUID, "1f 5 10 8 20"), _flag),
            ("cislo s lomitkem", _host, Owned(GUID, "16/0 5 10 8 20"), _flag),
            ("zaporne cislo", _host, Owned(GUID, "16 -5 10 8 20"), _flag),
            ("prazdny arguments", _host, "", _flag),
            ("GUID velkymi pismeny", _host, Owned(GUID.ToUpperInvariant()), _flag),
            ("GUID v zavorkach", _host, Owned("{" + GUID + "}"), _flag),
            ("guid bez oddelovniku", _host, Owned(GUID.Replace("-", "")), _flag),
            ("mimo ASCII pred prepinacem", _host, "\u00a0" + Owned(GUID), _flag),
            ("mimo ASCII za prepinacem", _host, _flag + "\u00a0" + GUID + " " + TAIL, _flag),
            ("mimo ASCII na konci payloadu", _host, Owned(GUID) + "\u00a0", _flag),
            ("CR uvnitr payloadu", _host, _flag + " " + GUID + " 16\r5 10 8 20", _flag),
            ("samotny surrogat v cesti commandu", _host + "\uD800", Owned(GUID), _flag),
            ("nul v payloadu", _host, _flag + " \0" + GUID + " " + TAIL, _flag),
            ("text prepinace mimo ASCII", _host, Owned(GUID), "--guard\u00a0"),
            ("dlouhy payload", _host, Owned(GUID) + " " + new string('x', 40000), _flag),
        };
        Section("E1", delegate
        {
            foreach (var c in e1Cases)
            {
                LastInput = c.Arguments;
                bool oracleOwned = ExecOracle(c.Command, _host, c.Arguments, out string oracleGuid);
                string oracle = Pair(oracleOwned, oracleGuid);

                string rawText = null;
                if (c.Arguments.Contains('\0') || c.Command.Contains('\0') || c.Flag.Contains('\0'))
                {
                    e1.NullSkips++;
                }
                else
                {
                    char[] buffer = new char[37];
                    int raw = ExecExport(c.Command, _host, c.Arguments, c.Flag, buffer, (uint)buffer.Length);
                    if (raw < 0) e1.DeclinedExport++;
                    else rawText = Pair(raw == 1, new string(buffer, 0, 36));
                }

                var ask = AskExec(c.Command, c.Arguments, c.Flag);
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

        // Sweep: BMP jednotka uvnitř jména přepínače a mezi přepínačem a GUID.
        var e1Sweep = new Tally();
        Section("E1-SWEEP", delegate
        {
            string[] shapes = { "--p{0}wer-plan-guard " + GUID + " " + TAIL,
                                _flag + "{0}" + GUID + " " + TAIL };
            for (int u = 0; u <= 0xFFFF; u++)
            {
                char unit = (char)u;
                for (int s = 0; s < shapes.Length; s++)
                {
                    string arguments = shapes[s].Replace("{0}", unit.ToString());
                    LastInput = arguments;
                    bool oracleOwned = ExecOracle(_host, _host, arguments, out string oracleGuid);
                    string oracle = Pair(oracleOwned, oracleGuid);
                    if (unit == '\0') { e1Sweep.NullSkips++; continue; }
                    char[] buffer = new char[37];
                    int raw = ExecExport(_host, _host, arguments, _flag, buffer, (uint)buffer.Length);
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
                (TaskXml(_host, Owned(GUID)), true, GUID),
                (TaskXml(_host.ToUpperInvariant(), Owned(GUID)), true, GUID),
                (TaskXml("C:\\Program Files\\Other Vendor\\OtherHost.exe", Owned(GUID)), false, ""),
                (TaskXml(_host, Owned(GUID) + " & del x"), false, ""),
                (TaskXml(_legacyCmd, Retired(GUID)), false, ""),
                (TaskXml(_host, Owned(GUID.ToUpperInvariant())), true, GUID),
                (TaskXml(_host, Owned("00000000-0000-0000-0000-000000000000")), true, "00000000-0000-0000-0000-000000000000"),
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

        // ---------- E4: migracni brana (retired cmd tvar) ----------
        // The retired task must be recognised here, because this is the only gate
        // that lets an upgraded machine replace its own old guard.
        var e4 = new Tally();
        string RetiredArgs(string guid, string tail, bool outerQuote, string script) =>
            "/D /S /C " + (outerQuote ? "\"\"" : "\"") + script + "\" " + guid +
            (tail.Length == 0 ? "" : " " + tail) + (outerQuote ? "\"" : "");
        const string DEC_HEX = "20 00000014 100 00000064 10 0000000a 8 00000008 15 0000000f";
        var e4Cases = new List<(string Label, string Command, string Arguments, string Script)>
        {
            ("registrace ze ziveho stroje", _legacyCmd, RetiredArgs("0edf4e96-2df5-46e6-843d-aca5b93e0861", DEC_HEX, true, _legacyScript), _legacyScript),
            ("bez vnejsi uvozovky", _legacyCmd, RetiredArgs(GUID, DEC_HEX, false, _legacyScript), _legacyScript),
            ("prepinace malymi", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, _legacyScript).Replace("/D /S /C", "/d /s /c"), _legacyScript),
            ("command velkymi pismeny", _legacyCmd.ToUpperInvariant(), RetiredArgs(GUID, DEC_HEX, true, _legacyScript), _legacyScript),
            ("tabulator oddeluje hodnoty", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, _legacyScript).Replace("100 00000064", "100\t00000064"), _legacyScript),
            ("vedouci mezery pred spousteci", _legacyCmd, "  " + RetiredArgs(GUID, DEC_HEX, true, _legacyScript), _legacyScript),
            ("jen GUID bez hodnot", _legacyCmd, RetiredArgs(GUID, "", true, _legacyScript), _legacyScript),
            ("hodnota navysovic", _legacyCmd, RetiredArgs(GUID, "20 00000014 100 00000064 10 0000000a 8 00000008 15 0000000f 99", true, _legacyScript), _legacyScript),
            ("hodnota s x", _legacyCmd, RetiredArgs(GUID, DEC_HEX.Replace("00000014", "0x14"), true, _legacyScript), _legacyScript),
            ("druhy prikaz", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, _legacyScript) + " & del x\"", _legacyScript),
            ("redirect pred ukoncovaci uvozovkou", _legacyCmd, RetiredArgs(GUID, DEC_HEX + " > log.txt", true, _legacyScript), _legacyScript),
            ("env expanze", _legacyCmd, RetiredArgs(GUID, DEC_HEX.Replace("100", "%V%"), true, _legacyScript), _legacyScript),
            ("cizi script na prvnim miste", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, "C:\\OtherVendor\\other-task.cmd"), _legacyScript),
            ("nasi cesta az za cizim prikazem", _legacyCmd, "/D /S /C \"C:\\Other\\task.cmd\" \"" + _legacyScript + "\" " + GUID, _legacyScript),
            ("bez prepinacu", _legacyCmd, "\"" + _legacyScript + "\" " + GUID + " " + DEC_HEX, _legacyScript),
            ("chybejici oddelovaci mezera", _legacyCmd, "/D /S /C" + _legacyScript, _legacyScript),
            ("host misto cmd.exe", _host, RetiredArgs(GUID, DEC_HEX, true, _legacyScript), _legacyScript),
            ("host flag misto skriptu", _legacyCmd, _flag + " " + GUID + " 20 100 10 8 15", _legacyScript),
            ("GUID velkymi pismeny", _legacyCmd, RetiredArgs(GUID.ToUpperInvariant(), DEC_HEX, true, _legacyScript), _legacyScript),
            ("GUID v zavorkach", _legacyCmd, RetiredArgs("{" + GUID + "}", DEC_HEX, true, _legacyScript), _legacyScript),
            ("GUID bez pomlcek", _legacyCmd, RetiredArgs(GUID.Replace("-", ""), DEC_HEX, true, _legacyScript), _legacyScript),
            ("nul GUID", _legacyCmd, RetiredArgs("00000000-0000-0000-0000-000000000000", "0 0", true, _legacyScript), _legacyScript),
            ("mimo ASCII pred /D", _legacyCmd, "\u00a0" + RetiredArgs(GUID, DEC_HEX, true, _legacyScript), _legacyScript),
            ("mimo ASCII mezi /C a skriptem", _legacyCmd, "/D /S /C \u00a0\"" + _legacyScript + "\" " + GUID, _legacyScript),
            ("CR uvnitr payloadu", _legacyCmd, RetiredArgs(GUID, DEC_HEX.Replace("100", "10\r0"), true, _legacyScript), _legacyScript),
            ("skript mimo ASCII", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, "C:\\ProgramData\\\u016e\\power-plan-guard.cmd"), "C:\\ProgramData\\\u016e\\power-plan-guard.cmd"),
            ("prazdny script", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, ""), ""),
            ("mimo ASCII v cesti commandu", _legacyCmd + "\uD800", RetiredArgs(GUID, DEC_HEX, true, _legacyScript), _legacyScript),
            ("nul v payloadu", _legacyCmd, RetiredArgs(GUID, DEC_HEX, true, _legacyScript).Replace("100", "10\00"), _legacyScript),
            ("chybejici ukoncovaci uvozovka", _legacyCmd, "/D /S /C \"\"" + _legacyScript + "\" " + GUID + " 20", _legacyScript),
        };
        Section("E4", delegate
        {
            foreach (var c in e4Cases)
            {
                LastInput = c.Arguments;
                bool oracleOwned = LegacyOracle(c.Command, c.Arguments, _legacyScript, out string oracleGuid);
                string oracle = Pair(oracleOwned, oracleGuid);

                string rawText = null;
                if (c.Arguments.Contains('\0') || c.Command.Contains('\0') || c.Script.Contains('\0'))
                {
                    e4.NullSkips++;
                }
                else
                {
                    char[] buffer = new char[37];
                    int raw = LegacyExport(c.Command, _legacyCmd, c.Arguments, c.Script, buffer, (uint)buffer.Length);
                    if (raw < 0) e4.DeclinedExport++;
                    else rawText = Pair(raw == 1, new string(buffer, 0, 36));
                }

                var ask = AskLegacy(c.Command, c.Arguments, c.Script);
                string wired = ask.Answered ? Pair(ask.Owned, ask.Guid) : null;
                if (!ask.Answered) e4.DeclinedFacade++;
                string finalAnswer = ask.Answered ? wired : oracle;
                if (wired != null && wired != oracle)
                    Diff(e4, "E4-FACADE", c.Label, c.Arguments, oracle, rawText, wired);
                if (finalAnswer != oracle)
                    Diff(e4, "E4-PROD", c.Label, c.Arguments, oracle, rawText, finalAnswer);
                e4.Compared++;
                if (rawText != null && rawText != oracle)
                    Diff(e4, "E4-EXPORT", c.Label, c.Arguments, oracle, rawText, wired);
            }
        });
        Report("E4", e4, e4Cases.Count);

        // XML konce do konce: migration gate musi priznat oba tvary a soucasna
        // generace musi zustat odmitnuta jako "neni nas soucasny strazce".
        var e4Xml = new Tally();
        Section("E4-XML", delegate
        {
            string TaskXml(string command, string arguments) =>
                "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
                "<RegistrationInfo><Description>\"" + GUID + "\"</Description></RegistrationInfo>" +
                "<Triggers/><Principals><Principal id=\"Author\"><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy></Settings>" +
                "<Actions Context=\"Authorizations\"><Exec><Command>" + Escape(command) +
                "</Command><Arguments>" + Escape(arguments) + "</Arguments></Exec></Actions></Task>";

            var fixtures = new List<(string Xml, bool Legacy, string Guid, bool Migratable, bool Current)>
            {
                (TaskXml(_legacyCmd, RetiredArgs("0edf4e96-2df5-46e6-843d-aca5b93e0861", DEC_HEX, true, _legacyScript)),
                    true, "0edf4e96-2df5-46e6-843d-aca5b93e0861", true, false),
                (TaskXml(_legacyCmd, RetiredArgs(GUID, DEC_HEX, false, _legacyScript)), true, GUID, true, false),
                (TaskXml(_legacyCmd.ToUpperInvariant(), RetiredArgs(GUID, DEC_HEX, true, _legacyScript)), true, GUID, true, false),
                (TaskXml(_legacyCmd, RetiredArgs(GUID, DEC_HEX, true, "C:\\Other\\task.cmd")), false, "", false, false),
                (TaskXml(_host, Owned(GUID)), false, "", true, true),
                (TaskXml(_legacyCmd, "/D /S /C \"\"" + _legacyScript + "\" " + GUID + " & del x\""), false, "", false, false),
                ("<Task><Triggers/></Task>", false, "", false, false),
            };
            foreach (var f in fixtures)
            {
                LastInput = f.Xml;
                object[] a = { f.Xml, string.Empty };
                bool legacy = (bool)_legacyXmlWired.Invoke(null, a);
                string guid = (string)a[1];
                bool migratable = (bool)_migratableWired.Invoke(null, new object[] { f.Xml });
                object[] b = { f.Xml, string.Empty };
                bool current = (bool)_execXmlWired.Invoke(null, b);
                e4Xml.Compared++;
                if (legacy != f.Legacy || guid != f.Guid || migratable != f.Migratable ||
                    current != f.Current)
                {
                    Diff(e4Xml, "E4-XML", "uloha", f.Xml,
                        Pair(f.Legacy, f.Guid) + "/migr=" + f.Migratable + "/cur=" + f.Current,
                        Pair(legacy, guid) + "/migr=" + migratable + "/cur=" + current, null);
                }
            }
        });
        Report("E4-XML", e4Xml, 7);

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
        for (int i = 0; i < 2000; i++) ExecExport(_host, _host, Owned(GUID), _flag, probeBuffer, 37);
        long exportMs = sw.ElapsedMilliseconds;
        sw.Restart();
        for (int i = 0; i < 2000; i++) AskStatus(StampOk(GUID), GUID, true);
        long facadeMs = sw.ElapsedMilliseconds;
        Line($"TIMING oracle={oracleMs}ms export={exportMs}ms facade={facadeMs}ms (2000 volani)");

        int total = e1.Diff + e1Sweep.Diff + xmlTally.Diff + e4.Diff + e4Xml.Diff +
                    e2.Diff + e2Sweep.Diff + e3.Diff + e3Sweep.Diff;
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
    'MIGRACE IsGuardTaskMigratable',
    'E1 srovnano=\d+ korpus=\d+ diffs=0',
    'E1-XML srovnano=7 korpus=7 diffs=0',
    'E4 srovnano=\d+ korpus=\d+ diffs=0',
    'E4-XML srovnano=7 korpus=7 diffs=0',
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
