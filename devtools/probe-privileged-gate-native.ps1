$ErrorActionPreference = 'Stop'

# Dávka 98: brána privileged spouštění se rozhoduje v jádře.
#
# PrivilegedProcessRunner je jediná brána, která řekne, že privilegovaný proces
# smí vůbec startovat. Její pravidla jsou dvě: seznam sedmi povolených
# spouštěcích souborů a jeden tvar argumentu pro každý z nich. Rozhodnutí je
# tedy čistá funkce nad textem, který už volající drží, a hranice, která musí
# být fail-closed - to je přesně to, co zákon portu dovoluje převést.
#
# Jednotkou parity je verdikt pro jednu dvojici (spouštěcí soubor, argumenty).
# Tři implementace běží nad týmiž vstupy:
#   Oracle   = managed pravidla, jak stála před portem (přepsaná zde, aby
#              zůstala čitelná i po portu - včetně regexů a int.TryParse);
#   Wired    = produkční `PrivilegedProcessRunner.IsAllowedExecutable` a
#              `IsAllowedArguments`, tedy cesta už native-first včetně
#              managed fallbacku, který v ní zůstal;
#   Answered = `RustNativeCore.TryReadPrivileged*Allowed`, které říká, zda o
#              vstup se jádro postaralo, nebo je to ne-verdikt pro fallback.
# Bez třetího měření by sonda prošla i tam, kde jádro chybí - obě cesty by
# vracely týž verdikt a nula rozdílů by znamenala jen to, že se přes hranici
# FFI nejelo.Proto musí být NATIVE_ANSWERS větší než nula.
#
# Okruh vstupů pochází ze 23 volajících míst (`PrivilegedProcessRunner.RunAsync`);
# tvary argumentů jsou přepsané z těch skutečných stavebních řádků, ne odhadnuté.
# GUID a názvy adaptérů jsou smyšlené, text řetězce je výrobní.
#
# Radič znaky (CR, LF, NUL) se srovnávají zvlášť: `ValidateRequest` je zamítne
# dřív, než by spustil pravidla, a proto je jádro nikdy nehodnotí - odpovídá na
# ně `-1` (ne-verdikt), nikdy `0`.
#
# Časové měření je tu kontrola, ne odůvodnění: brána běží jednou na spuštění
# procesu, takže ani řádové zrychlení by nebylo to, proč se portuje. Běží dvakrát;
# první průchod má JIT ohřev.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = @(
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Release\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll",
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Debug\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll"
) | Where-Object { Test-Path $_ } |
    Sort-Object { (Get-Item $_).LastWriteTimeUtc } -Descending |
    Select-Object -First 1
if (-not $coreDll) { throw 'Neexistuje SpankyhoOptimizer.Core.dll - sonda musí mířit na čerstvý Release nebo Debug.' }
if (-not (Test-Path $dllPath)) { throw "Neexistuje $dllPath" }

# LoadLibrary podle absolutní cesty naváže i modul, který facade zná jen ze
# základního jména, takže jádro odpovídá i při volání přes produkční cestu.
$env:PATH = (Split-Path $dllPath) + ';' + $env:PATH
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class PrivilegedGateProbe
{
    private const string Dll = @"__DLL__";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_privileged_executable_allowed(string file);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_privileged_arguments_allowed(
        string executable, string arguments);

    private static MethodInfo _executableRule;
    private static MethodInfo _argumentsRule;
    private static MethodInfo _validateRule;
    private static MethodInfo _tryExecutable;
    private static MethodInfo _tryArguments;
    private static int _differences;
    private static int _nativeAnswers;
    private static int _nativeDeclines;
    private static int _executableDeclines;
    private static readonly List<string> _report = new List<string>();

    public static string Run(string corpusPath, string corePath)
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        var core = Assembly.LoadFrom(corePath);
        var runner = core.GetType("SpankyhoOptimizer.Services.PrivilegedProcessRunner", true);
        var facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        _executableRule = runner.GetMethod("IsAllowedExecutable", All);
        _argumentsRule = runner.GetMethod("IsAllowedArguments", All);
        _validateRule = runner.GetMethod("ValidateRequest", All);
        _tryExecutable = facade.GetMethod("TryReadPrivilegedExecutableAllowed", All);
        _tryArguments = facade.GetMethod("TryReadPrivilegedArgumentsAllowed", All);
        Line("WIRED " + runner.Name + ".IsAllowedExecutable/IsAllowedArguments (produkční cesta)");

        var corpus = new List<string[]>();
        foreach (string row in File.ReadLines(corpusPath, Encoding.UTF8))
        {
            if (row.Length == 0 || row[0] == '#') continue;
            int tab = row.IndexOf('\t');
            if (tab < 0) throw new InvalidOperationException("Řádek bez oddělovače: " + row);
            corpus.Add(new[] { row[..tab], row[(tab + 1)..] });
        }
        Line("CORPUS_ROWS " + corpus.Count);

        int accepted = 0, refused = 0;
        foreach (string[] pair in corpus)
        {
            if (pair[1].Length == 0) throw new InvalidOperationException("Prázdný argument v okruhu: " + pair[0]);
            if (ArgumentsOracle(pair[0], pair[1])) accepted++; else refused++;
            Compare(pair[0], pair[1]);
        }
        Line("CORPUS_ACCEPTED " + accepted + " CORPUS_REFUSED " + refused);

        ControlCharactersAreNotJudged();
        Measure(corpus);
        Line("NATIVE_ANSWERS " + _nativeAnswers + " NATIVE_DECLINES " + _nativeDeclines +
            " EXECUTABLE_DECLINES " + _executableDeclines);
        // Okruh musi byt nenulovy v kazde trede: prijate tvary, zamitnute tvary a
        // ne-vezdiky, ktere nechavaji rozhodnout managed pravidla. Bez toho by
        // sonda prosela i nad prazdnym nebo jednotvarym okruhem.
        bool meaningful = _differences == 0 && accepted > 0 && refused > 0 &&
            _nativeAnswers > 0 && _nativeDeclines > 0;
        Line(meaningful ? "PARITY_OK" : "PARITY_FAIL differences=" + _differences +
            " accepted=" + accepted + " refused=" + refused +
            " answers=" + _nativeAnswers + " declines=" + _nativeDeclines);
        return string.Join(Environment.NewLine, _report);
    }

    private static void Compare(string executable, string arguments)
    {
        bool expectedExecutable = ExecutableOracle(executable);
        bool expected = ArgumentsOracle(executable, arguments);
        bool actualExecutable = (bool)_executableRule.Invoke(null, new object[] { executable });
        bool actual = (bool)_argumentsRule.Invoke(null, new object[] { executable, arguments });

        // TryRead*(exe, args, out bool) - návratová hodnota je "jádro odpovědělo",
        // verdikt leží v odkazovaném parametru.
        object[] cells = { executable, arguments, false };
        bool judged = (bool)_tryArguments.Invoke(null, cells);
        bool coreAnswer = (bool)cells[2];
        if (judged) _nativeAnswers++; else _nativeDeclines++;

        object[] nameCells = { executable, false };
        bool nameJudged = (bool)_tryExecutable.Invoke(null, nameCells);
        if (nameJudged && (bool)nameCells[1] != expectedExecutable)
            Diff("executable", executable, expectedExecutable, actualExecutable,
                (bool)nameCells[1]);
        if (!nameJudged) _executableDeclines++;

        bool differs = expectedExecutable != actualExecutable || expected != actual;
        // Ne-verdikt jádra nesmí nikdy znamenat jiný verdikt než staré pravidlo.
        if (judged && coreAnswer != expected) differs = true;
        if (differs) Diff("arguments", executable + " " + arguments, expected, actual,
            judged ? coreAnswer : actual);
    }

    private static void Diff(string what, string text, bool expected, bool actual, bool core)
    {
        _differences++;
        Line("DIFF " + what + " input=" + Show(text) +
            " oracle=" + expected + " wired=" + actual + " core=" + core);
    }

    /// ValidateRequest zamítne CR/LF/NUL dřív, než pravidla spustí, a jádro pro
    /// ně nemá verdikt nikdy - ani `0`, které by bylo pravdivou odpovědí.
    private static void ControlCharactersAreNotJudged()
    {
        var control = new (string Exe, string Args)[]
        {
            ("powercfg.exe", "/setactive SCHEME_CURRENT\r"),
            ("powercfg.exe", "/setactive SCHEME_CURRENT\n"),
            ("netsh.exe", "interface ipv4 set subinterface \"E\" mtu=1492 store=persistent\u0000"),
            ("sfc.exe", "\n/scannow"),
            ("dism.exe", "/Online /Cleanup-Image /RestoreHealth\r\n")
        };
        foreach (var (exe, args) in control)
        {
            // NUL v C# retezci LPWStr useka, proto ne-verdikt overuje facade,
            // ktera znak zamitne jeste pred hranici; jadro se meri tam, kam se
            // text bez NUL dostane cely. Spolecny zaklad je ValidateRequest:
            // ten musi proces zamitnout, ať už pravidla dopadnou jakkoli.
            object[] cells = { exe, args, false };
            bool judged = (bool)_tryArguments.Invoke(null, cells);
            int core = args.Contains('\0') ? -1 : spanky_privileged_arguments_allowed(exe, args);
            bool refused = RefusedByProduction(exe, args);
            bool ok = !judged && core < 0 && refused;
            Line("CONTROL " + Show(args) + " core=" + core +
                " facade=" + (judged ? "answered" : "declined") +
                " validate_request_refused=" + refused + (ok ? " declined" : " UNEXPECTED"));
            if (!ok) _differences++;
        }

        // Název, který ToLowerInvariant může složit do ASCII písmene, jádro
        // nehodnotí; o něm stále rozhoduje managed seznam.
        int nameVerdict = spanky_privileged_executable_allowed("\u0130pconfig.exe");
        Line("NAME_FOLD core=" + nameVerdict + (nameVerdict < 0 ? " declined" : " UNEXPECTED"));
        if (nameVerdict >= 0) _differences++;
    }

    /// Text s řídícím znakem nesmí produkční cesta pustit: `ValidateRequest` ho
    /// zavrhne dřív, než pravidla vůbec začnou, a to platí i po portu.
    private static bool RefusedByProduction(string exe, string args)
    {
        try
        {
            _validateRule.Invoke(null, new object[] { exe, args });
            return false;
        }
        catch (TargetInvocationException failure)
        {
            return failure.InnerException is InvalidOperationException;
        }
    }

    private static void Measure(List<string[]> corpus)
    {
        for (int pass = 1; pass <= 2; pass++)
        {
            var oracleWatch = Stopwatch.StartNew();
            foreach (string[] pair in corpus)
            {
                ExecutableOracle(pair[0]);
                ArgumentsOracle(pair[0], pair[1]);
            }
            oracleWatch.Stop();

            var coreWatch = Stopwatch.StartNew();
            foreach (string[] pair in corpus)
            {
                spanky_privileged_executable_allowed(pair[0]);
                spanky_privileged_arguments_allowed(pair[0], pair[1]);
            }
            coreWatch.Stop();

            var wiredWatch = Stopwatch.StartNew();
            foreach (string[] pair in corpus)
            {
                _executableRule.Invoke(null, new object[] { pair[0] });
                _argumentsRule.Invoke(null, new object[] { pair[0], pair[1] });
            }
            wiredWatch.Stop();

            if (pass == 2)
                Line("TIMINGS pass2 rows=" + corpus.Count +
                    " managed=" + Ms(oracleWatch) + "ms core=" + Ms(coreWatch) +
                    "ms wired=" + Ms(wiredWatch) + "ms ratio_managed_core=" +
                    (oracleWatch.Elapsed.TotalMilliseconds / coreWatch.Elapsed.TotalMilliseconds).ToString("0.00") + "x");
        }
    }

    private static string Ms(Stopwatch watch) => watch.Elapsed.TotalMilliseconds.ToString("0.000");

    // ---- Oracle: managed pravidla přesně tak, jak stála před portem. ----

    private static readonly Regex GuidRegex = new Regex(
        @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string LoweredName(string file) =>
        Path.GetFileName(file).ToLowerInvariant();

    private static bool ExecutableOracle(string file)
    {
        string name = LoweredName(file);
        return name is "netsh.exe" or "powercfg.exe" or "pnputil.exe" or "dism.exe"
            or "sfc.exe" or "ipconfig.exe" or "usoclient.exe";
    }

    private static bool ArgumentsOracle(string executable, string arguments)
    {
        // ValidateRequest název snižuje dřív, než pravidla spustí, a switch pak
        // porovnává ordinálně - oracle nesmi skládat znovu.
        string args = arguments.Trim();
        return executable switch
        {
            "netsh.exe" => Netsh(args),
            "powercfg.exe" => PowerCfg(args),
            "pnputil.exe" => PnpUtil(args),
            "dism.exe" => args.Equals("/Online /Cleanup-Image /RestoreHealth", StringComparison.OrdinalIgnoreCase),
            "sfc.exe" => args.Equals("/scannow", StringComparison.OrdinalIgnoreCase),
            "ipconfig.exe" => args.Equals("/flushdns", StringComparison.OrdinalIgnoreCase),
            "usoclient.exe" => args.Equals("StartScan", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool Netsh(string args)
    {
        if (args.StartsWith("dnsclient set dnsserver ", StringComparison.OrdinalIgnoreCase) ||
            args.StartsWith("dnsclient add dnsserver ", StringComparison.OrdinalIgnoreCase))
            return args.Contains(" name=\"", StringComparison.OrdinalIgnoreCase) &&
                   args.Contains(" address=", StringComparison.OrdinalIgnoreCase);

        return Regex.IsMatch(
            args,
            "^interface ipv[46] set subinterface \\\"[^\\\"\\r\\n]+\\\" mtu=[0-9]{3,4} store=persistent$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
    }

    private static bool PowerCfg(string args)
    {
        string[] parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && parts[0].Equals("/setactive", StringComparison.OrdinalIgnoreCase))
            return SchemeToken(parts[1]);

        if (parts.Length == 2 && parts[0].Equals("/delete", StringComparison.OrdinalIgnoreCase))
            return GuidRegex.IsMatch(parts[1]);

        if (parts.Length == 2 && parts[0].Equals("/duplicatescheme", StringComparison.OrdinalIgnoreCase))
            return parts[1].Equals("SCHEME_BALANCED", StringComparison.OrdinalIgnoreCase);

        if (parts.Length == 5 && parts[0].Equals("/setacvalueindex", StringComparison.OrdinalIgnoreCase))
            return SchemeToken(parts[1]) && SettingToken(parts[2]) && SettingToken(parts[3])
                && int.TryParse(parts[4], out _);

        if (args.StartsWith("/changename ", StringComparison.OrdinalIgnoreCase))
        {
            int firstSpace = args.IndexOf(' ');
            int secondSpace = args.IndexOf(' ', firstSpace + 1);
            if (secondSpace <= firstSpace) return false;
            string guid = args.Substring(firstSpace + 1, secondSpace - firstSpace - 1);
            string planName = args.Substring(secondSpace + 1).Trim();
            return GuidRegex.IsMatch(guid) &&
                   planName.Equals("\"Spankyho Performance\"", StringComparison.Ordinal);
        }

        return false;
    }

    private static bool SchemeToken(string token) =>
        GuidRegex.IsMatch(token) ||
        token.Equals("SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase) ||
        token.Equals("SCHEME_BALANCED", StringComparison.OrdinalIgnoreCase);

    private static bool SettingToken(string token) =>
        GuidRegex.IsMatch(token) ||
        Regex.IsMatch(token, "^[A-Za-z0-9_\\-]+$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static bool PnpUtil(string args)
    {
        if (Regex.IsMatch(
                args,
                "^/export-driver \\\"oem[0-9]+\\.inf\\\" \\\"[^\\\"\\r\\n]+\\\"$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100)))
            return true;

        return Regex.IsMatch(
            args,
            "^/remove-device \\\"(?:USB|HID)\\\\\\\\[^\\\"\\r\\n]+\\\"$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
    }

    private static string Show(string text)
    {
        if (text.Length > 76) text = text[..76] + "...";
        return "\"" + text.Replace("\r", "\\r").Replace("\n", "\\n")
                          .Replace("\0", "\\0").Replace("\"", "'") + "\"";
    }

    private static void Line(string text) => _report.Add(text);
}
'@

$source = $source.Replace('__DLL__', $dllPath)
Add-Type -Language CSharp -TypeDefinition $source | Out-Null

# Výrobní tvary ze 23 volajících míst.
$guid = '0f1b5a3c-1e2d-4c3b-9a8f-7d6c5b4a3928'
$cpuSub = '54ce97d5-3d44-4218-8e55-7b3b9f2e4f10'
$epp = 'eaecb033-d5c1-4919-b689-9e2e731a208f'
$usbSub = '2a848624-c993-4b58-8b8d-ec02caf05dd0'
$usbSetting = 'fc95af31-2775-4a59-b730-3f7a88633bda'
$nbsp = [string][char]0x00A0

$rows = New-Object 'System.Collections.Generic.List[string]'
function Add-Row([string]$exe, [string]$arguments) {
    # Jmeno parametru $args by v PowerShell kolovalo automatickou promennou a
    # hodnota by bila tiše zahozena - sonda by merila prazdne argumenty.
    if ($arguments.Contains("`r") -or $arguments.Contains("`n") -or $arguments.Contains([char]0)) {
        throw "Řídicí znaky patří do sekce CONTROL v sondě: $exe $arguments"
    }
    if ($arguments.Length -eq 0) { throw "Prázdný argument: $exe" }
    $rows.Add("$exe`t$arguments")
}

# powercfg - AdaptivePowerRuntimeService, PerformanceProfilesService, WindowsActions
Add-Row 'powercfg.exe' "/setactive $guid"
Add-Row 'powercfg.exe' '/setactive SCHEME_CURRENT'
Add-Row 'powercfg.exe' '/setactive SCHEME_BALANCED'
Add-Row 'powercfg.exe' '/setactive scheme_current'
Add-Row 'powercfg.exe' '/duplicatescheme SCHEME_BALANCED'
Add-Row 'powercfg.exe' '/delete SCHEME_BALANCED'
Add-Row 'powercfg.exe' "/delete $guid"
Add-Row 'powercfg.exe' "/changename $guid ""Spankyho Performance"""
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN 5"
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX 100"
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_DISK DISKIDLE 0"
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_VIDEO VIDEOIDLE 0"
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_SLEEP STANDBYIDLE 0"
Add-Row 'powercfg.exe' "/setacvalueindex $guid SUB_SLEEP HIBERNATEIDLE 0"
Add-Row 'powercfg.exe' "/setacvalueindex $guid $cpuSub $epp 44"
Add-Row 'powercfg.exe' "/setacvalueindex $guid $cpuSub ATOMICCONFIG 6"
Add-Row 'powercfg.exe' "/setacvalueindex SCHEME_CURRENT $usbSub $usbSetting 0"
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN 5 6'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN +5'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN -5'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN 2147483647'
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN 2147483648'
Add-Row 'powercfg.exe' "/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN ${nbsp}5"
Add-Row 'powercfg.exe' "/setacvalueindex SCHEME_CURRENT PROC${nbsp}THROTTLEMIN PROCTHROTTLEMIN 5"
Add-Row 'powercfg.exe' '/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN five'
Add-Row 'powercfg.exe' '/setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMIN 5'
Add-Row 'powercfg.exe' '/setactive'
Add-Row 'powercfg.exe' '/setactive 0f1b5a3c-1e2d-4c3b-9a8f-7d6c5b4a392'
Add-Row 'powercfg.exe' ' /setactive SCHEME_CURRENT '
Add-Row 'powercfg.exe' "/changename $guid ""Jiný plan"""
Add-Row 'powercfg.exe' "/changename $guid  ""Spankyho Performance"""
Add-Row 'powercfg.exe' '/changename'
Add-Row 'powercfg.exe' "/query $guid"

# netsh - DnsProfileService (dnsclient), WindowsModernizerService (mtu)
Add-Row 'netsh.exe' 'dnsclient set dnsserver name="Ethernet" source=static address=1.1.1.1 validate=no'
Add-Row 'netsh.exe' 'dnsclient set dnsserver name="Wi-Fi" source=static address=2606:4700:4700::1111 validate=no'
Add-Row 'netsh.exe' 'dnsclient add dnsserver name="Ethernet" address=8.8.8.8 index=2 validate=no'
Add-Row 'netsh.exe' 'dnsclient set dnsserver name="Ethernet" source=dhcp'
Add-Row 'netsh.exe' 'dnsclient add dnsserver name=Ethernet address=8.8.8.8 index=2 validate=no'
Add-Row 'netsh.exe' 'dnsclient set dnsserver source=static address=1.1.1.1 validate=no'
Add-Row 'netsh.exe' 'DNSCLIENT SET DNSSERVER NAME="Ethernet" ADDRESS=1.1.1.1'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Ethernet" mtu=1492 store=persistent'
Add-Row 'netsh.exe' 'interface ipv6 set subinterface "Wi-Fi" mtu=1280 store=persistent'
Add-Row 'netsh.exe' 'INTERFACE IPV4 SET SUBINTERFACE "ETH" MTU=1500 STORE=PERSISTENT'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Ethernet" mtu=99 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Ethernet" mtu=15000 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Ethernet" mtu=1500 store=active'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Ethernet" mtu=1492'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface Ethernet mtu=1492 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "" mtu=1492 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Eth net" mtu=1492 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Eth net" mtu=1492 store=persistent extra'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Eth!net" mtu=1492 store=persistent'
Add-Row 'netsh.exe' 'interface ipv4 set subinterface "Eth net" mtu=1492 store=persistent'

# pnputil - DriverInventoryService (export), StartupAndSystemServices (remove)
Add-Row 'pnputil.exe' '/export-driver "oem12.inf" "C:\Users\spanky\Downloads\drivers"'
Add-Row 'pnputil.exe' '/export-driver "oem.inf" "C:\Users\spanky\Downloads\drivers"'
Add-Row 'pnputil.exe' '/export-driver "oem12.inf" C:\Users\spanky\Downloads'
Add-Row 'pnputil.exe' 'export-driver "oem12.inf" "C:\Users\spanky\Downloads\drivers"'
Add-Row 'pnputil.exe' '/remove-device "USB\VID_046D&PID_C52B\6&1a2b3c4d&0&2"'
Add-Row 'pnputil.exe' '/remove-device "HID\VID_046D&PID_C085\5&7a1b2c3&0&0"'
Add-Row 'pnputil.exe' '/REMOVE-DEVICE "usb\vid_046d&pid_c52b\6&1"'
Add-Row 'pnputil.exe' '/remove-device "PCI\VEN_8086&DEV_1901\3&11583659&0&10"'
Add-Row 'pnputil.exe' '/remove-device "USB VID_046D&PID_C52B"'
Add-Row 'pnputil.exe' '/remove-device "USB\\VID_046D&PID_C52B\6&1"'
Add-Row 'pnputil.exe' '/enum-drivers'

# zbytek kontraktu - jeden literal na jednoho spouštěče
Add-Row 'dism.exe' '/Online /Cleanup-Image /RestoreHealth'
Add-Row 'dism.exe' '/online /cleanup-image /restorehealth'
Add-Row 'dism.exe' '/Online /Cleanup-Image /ScanHealth'
Add-Row 'dism.exe' '/Online /Cleanup-Image /RestoreHealth '
Add-Row 'sfc.exe' '/scannow'
Add-Row 'sfc.exe' '/SCANNOW'
Add-Row 'sfc.exe' '/scannow /offbootdir=C:\'
Add-Row 'ipconfig.exe' '/flushdns'
Add-Row 'ipconfig.exe' '/FlushDNS'
Add-Row 'ipconfig.exe' '/all'
Add-Row 'usoclient.exe' 'StartScan'
Add-Row 'usoclient.exe' 'startscan'
Add-Row 'usoclient.exe' 'StartInstall'
Add-Row 'UsoClient.exe' 'StartScan'
Add-Row 'C:\Windows\System32\powercfg.exe' '/setactive SCHEME_CURRENT'
Add-Row 'C:\Windows\System32\NETSH.EXE' '/flushdns'
Add-Row 'reg.exe' 'add HKLM\Software /v X'
Add-Row 'sc.exe' 'stop wuauserv'
Add-Row 'bcdedit.exe' '/set {current} disabled'
Add-Row 'notepad.exe' '/help'

$corpusPath = Join-Path $env:TEMP 'privileged-gate-corpus.tsv'
[System.IO.File]::WriteAllLines($corpusPath, [string[]]$rows, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "CORPUS_WRITTEN $((Get-Item $corpusPath).Length) B rows=$($rows.Count)"

$result = [PrivilegedGateProbe]::Run($corpusPath, $coreDll)
Write-Host $result
if ($result -notmatch 'PARITY_OK') { throw 'Brána privileged spouštění se nad výrobním okruhem neshodla.' }
