$ErrorActionPreference = 'Stop'

# Davka 104: ctyri argumenty, kterym vidí strojový zápis před sebou, odpovídá jádro.
#
# Bus instance ID před `pnputil /remove-device` (`UsbDeviceService.RemoveAsync`),
# tři textové konjunkce manifestu před stažením a spuštěním assetu
# (`AppUpdateService.IsGithubManifest`), celá jména launcheru před zápisem do
# položek po spuštění (`LauncherProcessMatcher.StartupMatches`) a dvě jehly
# před nabídkou Exostenza (`GpuDriverService.IsExostenzaCompatible`). Portuje je
# zákon z dávek 93 a 98-103: omyl ve svolující straně smaže cizí zařízení,
# spustí cizí binárku nebo vypne položku po spuštění, kterou uživatel
# nejmenoval, tedy hranice musí být fail-closed.
#
# Jednotkou parity je jeden verdikt nad jedním vstupem. Nad týmiž vstupy běží:
#   Oracle   = managed pravidla přesně tak, jak stala před portem;
#   Wired    = produkční native-first cesta (app metoda přes RustNativeCore
#              wrapper s nedotčeným managed fallbackem);
#   Export   = syrová C funkce jádra (verdikty 1/0/-1).
# Wrapper odmítá vstup, který nemůže číst celek: NUL, LF uvnitř názvu procesu,
# jednotlivý argument nad 1 048 575 jednotek a jehlu mimo ASCII; každý takový
# vstup musí na produkční cestě skončit u téhož verdiktu jako oracle, ne u nového.
#
# Sweepy: BMP jednotka v každé pozici jehel USB/HID včetně separátoru, BMP
# jednotka bezprostředně vedle značky launcheru a vedle procesního jména
# z obou stran a konce hashe - na měřeném faktu, že produkční ignore-case
# srovnávací stroj nikdy nesloží jednotku >= U+0080 na ASCII jednotku, takže
# jádro akcentovanou cestu odpoví, neodmítá.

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

# Sonda nemění systém: nikam nezapisuje, jen volá C# a C funkce.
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

public static class GuardsProbe
{
    public static string Core;

    private const string Dll = "__DLL__";
    private const uint ExpectedAbi = 0x000D4100;
    private const int ReadLimit = 1_048_575;

    [DllImport(Dll, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint VersionExport();

    [DllImport(Dll, EntryPoint = "spanky_device_instance_id_is_bus_enumeration", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int BusExport(string instanceId);

    [DllImport(Dll, EntryPoint = "spanky_github_asset_manifest_is_verifiable", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ManifestExport(string algorithm, string signature, string digest);

    [DllImport(Dll, EntryPoint = "spanky_launcher_startup_matches", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int LauncherExport(string launcher, string processNames, string entryName, string command);

    [DllImport(Dll, EntryPoint = "spanky_gpu_supports_exostenza", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ExostenzaExport(string vendor, string name);

    private static readonly StringBuilder Out = new();
    private static void Line(string text) { Out.AppendLine(text); }

    // ----- Oracles: managed pravidla presne tak, jak stala pred portem. -----

    private static bool BusOracle(string id) =>
        Regex.IsMatch(id, "^(USB|HID)\\\\", RegexOptions.IgnoreCase);

    private static bool ManifestOracle(string algorithm, string signature, string digest) =>
        string.Equals(algorithm, "GITHUB-ASSET-SHA256", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(signature) &&
        Regex.IsMatch(digest ?? string.Empty, "^[0-9a-fA-F]{64}$");

    private static bool IsPart(char value) =>
        char.IsLetterOrDigit(value) || value is '_' or '-' or '.';

    private static bool ContainsWholeName(string text, string name, bool executableSuffix = false)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(name)) return false;
        int offset = 0;
        while ((offset = text.IndexOf(name, offset, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int end = offset + name.Length;
            bool left = offset == 0 || !IsPart(text[offset - 1]);
            bool right = end == text.Length || !IsPart(text[end]);
            if (!right && executableSuffix &&
                text.AsSpan(end).StartsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                int after = end + 4;
                right = after == text.Length || !IsPart(text[after]);
            }
            if (left && right) return true;
            offset++;
        }
        return false;
    }

    private static bool LauncherOracle(string launcher, string[] names, string entry, string command)
    {
        if (ContainsWholeName(entry, launcher) || ContainsWholeName(command, launcher)) return true;
        foreach (string name in names)
        {
            if (name.Equals("Agent", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("upc", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ContainsWholeName(command, name, executableSuffix: true)) return true;
        }
        return false;
    }

    private static bool ExostenzaOracle(string vendor, string name) =>
        vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
        name.Contains("RTX", StringComparison.OrdinalIgnoreCase);

    // ----- Bookkeeping. -----

    private sealed class Tally
    {
        public int Compared, Diff, DeclinedExport, DeclinedFacade;
        public readonly List<string> Notes = new();
    }

    private static void Diff(Tally t, string kind, string label, string input, bool oracle, int raw, bool wired)
    {
        t.Diff++;
        if (t.Notes.Count < 8)
            t.Notes.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{kind} DIFF {label} vstup={Show(input)} oracle={oracle} export={raw} wired={wired}"));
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

    // Reflection handles on the production crossing points.
    private static Assembly _core;
    private static MethodInfo _facadeBus, _facadeLauncher, _facadeExostenza;
    private static MethodInfo _launcherWired, _manifestWired, _exostenzaWired;

    private static (bool Answered, bool Value) Facade(MethodInfo facade, params object[] inputs)
    {
        object[] args = new object[inputs.Length + 1];
        Array.Copy(inputs, args, inputs.Length);
        bool answered = (bool)facade.Invoke(null, args);
        return (answered, answered ? (bool)args[^1] : false);
    }

    public static string Run()
    {
        uint abi = VersionExport();
        Line("ABI 0x" + abi.ToString("X8"));
        if (abi != ExpectedAbi)
            throw new InvalidOperationException($"Ocekavano ABI 0x{ExpectedAbi:X8}, jadro dava 0x{abi:X8}");

        _core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type facade = _core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        _facadeBus = facade.GetMethod("TryReadDeviceInstanceIdIsBusEnumeration", All)
            ?? throw new InvalidOperationException("TryReadDeviceInstanceIdIsBusEnumeration chybi");
        _facadeLauncher = facade.GetMethod("TryReadLauncherStartupMatch", All)
            ?? throw new InvalidOperationException("TryReadLauncherStartupMatch chybi");
        _facadeExostenza = facade.GetMethod("TryReadGpuSupportsExostenza", All)
            ?? throw new InvalidOperationException("TryReadGpuSupportsExostenza chybi");
        Type matcher = _core.GetType("SpankyhoOptimizer.Services.LauncherProcessMatcher", true);
        _launcherWired = matcher.GetMethod("StartupMatches", All)
            ?? throw new InvalidOperationException("LauncherProcessMatcher.StartupMatches chybi");
        Type update = _core.GetType("SpankyhoOptimizer.Services.AppUpdateService", true);
        _manifestWired = update.GetMethod("ManifestTextIsVerifiable", All)
            ?? throw new InvalidOperationException("AppUpdateService.ManifestTextIsVerifiable chybi");
        Type gpu = _core.GetType("SpankyhoOptimizer.Services.GpuDriverService", true);
        _exostenzaWired = gpu.GetMethod("IsExostenzaCompatible", All)
            ?? throw new InvalidOperationException("GpuDriverService.IsExostenzaCompatible chybi");
        Line("WIRED StartupMatches / ManifestTextIsVerifiable / IsExostenzaCompatible / 3x facade Try");

        // ---------- USB: bus pred pnputil /remove-device ----------
        var usb = new Tally();
        var usbInputs = new List<string>
        {
            "USB\\VID_046D&PID_C08B", "usb\\vid_046d&pid_c08b", "HID\\VID_045E&PID_07A4",
            "USB\\", "USB", "USBX", "XUSB\\VID_0", "PCI\\VEN_8086", "BTHENUM\\",
            "", " ", "USB VID_0", "USB/VID_0", "\\USB\\VID_0", "USB\r\\VID_0",
            "US\u017F\\Device", "H\u0131D\\Device", "\u212ASB\\Device",
            "USB\\Kl\u00e1vesnice \u010clov\u011bk", "USB\0X",
        };
        Section("USB", delegate
        {
            foreach (string id in usbInputs) ProbeBus(usb, id);
            // BMP sweep: kazda jednotka v kazde pozici jehel - i na miste separátoru.
            var sb = new StringBuilder();
            for (int u = 0; u <= 0xFFFF; u++)
            {
                string unit = new string((char)u, 1);
                foreach (string shape in new[] { "_SB", "U_B", "US_", "USB_" })
                {
                    sb.Clear();
                    for (int i = 0; i < shape.Length; i++)
                        sb.Append(shape[i] == '_' ? unit : shape[i]);
                    sb.Append('X');
                    try { ProbeBus(usb, sb.ToString()); }
                    catch (Exception inner)
                    {
                        throw new InvalidOperationException(
                            $"SWEEP u={u} shape={shape} vstup={Show(sb.ToString())}", inner);
                    }
                }
            }
        });
        Report("USB", usb, usbInputs.Count);
        Line($"USB_SWEEP jednotek=65536 tvaru=4 bez_rozdilu={usb.Diff == 0}");

        // ---------- MANIFEST: tri textove konjunkce pred stazenim ----------
        var man = new Tally();
        const string hex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string upper = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
        const string officialUrl = "https://github.com/Spankycze/Glass-Optimizer/releases/download/v17.106.0/Glass_Optimizer_Setup_Compact.exe";
        var manifests = new (string Algo, string Sig, string Digest, string Label)[]
        {
            ("GITHUB-ASSET-SHA256", "sig", hex, "kanonicky"),
            ("github-asset-sha256", "sig", hex, "mala pismena"),
            ("GitHub-Asset-Sha256", "MIIC...", hex, "smisena"),
            ("GITHUB-ASSET-SHA256", "sig", upper, "velky hex"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "0", "65 znaku"),
            ("GITHUB-ASSET-SHA256", "sig", hex[..63], "63 znaku"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\n", "odklef na konci"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\r", "CR na konci"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\n\n", "dva LF"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\r\n", "CRLF"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\u0085", "NEL"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "\u2028", "LS"),
            ("GITHUB-ASSET-SHA256", "sig", hex + " ", "mezera"),
            ("GITHUB-ASSET-SHA256", "sig", hex + "g", "hex mimo abecedu"),
            ("GITHUB-ASSET-SHA256", "sig", "", "prazdny digest"),
            ("GITHUB-ASSET-SHA256", "", hex, "prazdny podpis"),
            ("GITHUB-ASSET-SHA256", "   ", hex, "bily podpis"),
            ("", "sig", hex, "prazdny algoritmus"),
            ("SHA256WITHRSA", "sig", hex, "cizi algoritmus"),
            ("GITHUB-ASSET-SHA25\u0130", "sig", hex, "algoritmus s I dot"),
            ("GITHUB-ASSET-SHA256\u0131", "sig", hex, "algoritmus s i bez tecky"),
            ("GITHUB-ASSET-SHA256\u212A", "sig", hex, "algoritmus s Kelvinem"),
        };
        Type manifestType = _core.GetType("SpankyhoOptimizer.Services.AppUpdateManifest", true);
        Section("MANIFEST", delegate
        {
            foreach (var m in manifests)
            {
                bool oracle = ManifestOracle(m.Algo, m.Sig, m.Digest);
                int raw = ManifestExport(m.Algo, m.Sig, m.Digest);
                object manifest = Activator.CreateInstance(manifestType,
                    "17.106.0", officialUrl, m.Digest, null, m.Sig, m.Algo);
                bool wired = (bool)_manifestWired.Invoke(null, new object[] { manifest });
                man.Compared++;
                if (raw >= 0 && (raw != 0) != oracle) Diff(man, "MANIFEST", m.Label, m.Digest, oracle, raw, wired);
                if (wired != oracle) Diff(man, "WIRED-MANIFEST", m.Label, m.Digest, oracle, raw, wired);
                if (raw < 0) man.DeclinedExport++;
            }
        });
        Report("MANIFEST", man, manifests.Length);

        // ---------- LAUNCHER: cela jmena pred zapisem do polozek ----------
        var lau = new Tally();
        var fixtures = new (string L, string[] N, string E, string C, bool Declines)[]
        {
            ("Battle.net", new[]{ "Battle.net", "Agent" }, "Battle.net", @"C:\Games\Battle.net\Battle.net.exe", false),
            ("Battle.net", new[]{ "Battle.net", "Agent" }, "SecurityAgent", @"C:\Tools\SecurityAgent.exe", false),
            ("Battle.net", new[]{ "Battle.net", "Agent" }, "Backup Agent", @"C:\Tools\Agent.exe", false),
            ("Discord", new[]{ "Discord" }, "Update", @"C:\User\Discord\Update.exe --processStart Discord.exe", false),
            ("Discord", new[]{ "Discord" }, "Discordant Helper", @"C:\Tools\Discordant.exe", false),
            ("Steam", new[]{ "steamwebhelper" }, "Steamroller", @"C:\Tools\steamwebhelper2.exe", false),
            ("Steam", new[]{ "steamwebhelper" }, "Steam", @"C:\Games\Steam\steam.exe", false),
            ("Epic Games", new[]{ "EpicWebHelper" }, "Epic Launcher", @"C:\Games\EpicWebHelper.exe", false),
            ("Ubisoft Connect", new[]{ "upc", "UbisoftConnect" }, "BackupUPC", @"C:\Tools\Backupupc.exe", false),
            ("Discord", new[]{ "Discord" }, "Spustit Discord", @"C:\Hry\Discord\Discord.exe", false),
            ("Discord", new[]{ "Discord" }, "SpustitDiscord", @"C:\Hry\Jiny\app.exe", false),
            ("Discord", new[]{ "Discord" }, "Spustit-Discord", @"C:\Hry\Jiny\app.exe", false),
            ("Discord", new[]{ "Discord" }, "\u010c Discord", @"C:\Hry\Jiny\app.exe", false),
            ("Discord", new[]{ "Discord" }, "\u010c Discord\u00e1", @"C:\Hry\Jiny\app.exe", false),
            ("Discord", new[]{ "Discord" }, "\uD83D\uDE00Discord", @"C:\Hry\Jiny\app.exe", false),
            ("Discord", new[]{ "Discord" }, "Discord\uD83D\uDE00.exe", @"C:\Hry\Jiny\app.exe", false),
            ("Steam", new[]{ "steamwebhelper" }, "Nothing", @"C:\Games\Steam\steamwebhelper.exe", false),
            ("Steam", new[]{ "steamwebhelper" }, "Nothing", @"C:\Games\Steam\STEAMWEBHELPER.EXE", false),
            ("Steam", new[]{ "steamwebhelper" }, "Nothing", @"C:\Games\Steam\steamwebhelper2.exe", false),
            ("Steam", new[]{ "steamwebhelper" }, "Nothing", @"C:\Games\Steam\steamwebhelperx", false),
            ("Steam", new[]{ "steamwebhelper" }, "Nothing", "steamwebhelper.exe", false),
            ("Steam", Array.Empty<string>(), "Steam", @"C:\Games\Steam\steam.exe", false),
            ("Steam", Array.Empty<string>(), "Nothing", @"C:\Games\Other\app.exe", false),
            ("Steam", new[]{ "steamwebhelper", "" }, "Nothing", @"C:\A\b.exe", false),
            ("Steam", new[]{ "steamwebhelper", "steamwebhelper" }, "Nothing", @"C:\A\steamwebhelper.exe", false),
            ("Battle.net", new[]{ "Agent" }, "Updater", @"C:\Tools\SecurityAgent.exe", false),
            ("Battle.net", new[]{ "Agent" }, "Battle.net Updater", @"C:\Tools\anything.exe", false),
            ("Ubisoft Connect", new[]{ "UPC" }, "Gamer", @"C:\Tools\upc.exe", false),
            // Jehla mimo ASCII: wrapper odmítá a produkce padá na managed pravidlo.
            ("Discord", new[]{ "Disc\u00f3rd" }, "Nothing", @"C:\Games\Discord\Discord.exe", true),
            ("Discord", new[]{ "Discord" }, "Nothing", @"C:\Games\Disc\u00f3rd\Discord.exe", false),
        };
        Section("LAUNCHER", delegate
        {
            foreach (var f in fixtures) ProbeLauncher(lau, f.L, f.N, f.E, f.C, f.Declines);
            // LF uvnitr jmena: wrapper odmítá, produkce padá na managed pravidlo.
            ProbeLauncher(lau, "Steam", new[] { "steam\nwebhelper" }, "Nothing", @"C:\A\steamwebhelper.exe", true);
            // Text nad limitem čtení: export vrací -1, produkce padá na managed pravidlo.
            string huge = new string('a', 1_100_000);
            ProbeLauncher(lau, "Steam", new[] { "steamwebhelper" }, "Nothing", huge + "steamwebhelper.exe", true);
            // BMP sweep: jednotka bezprostředně vedle značky i vedle jména procesu.
            for (int u = 0; u <= 0xFFFF; u++)
            {
                string unit = new string((char)u, 1);
                ProbeLauncher(lau, "Discord", new[] { "Discord" }, "Nothing", unit + "Discord", false);
                ProbeLauncher(lau, "Discord", new[] { "Discord" }, "Nothing", "Discord" + unit, false);
                ProbeLauncher(lau, "Steam", new[] { "steamwebhelper" }, "Nothing", unit + "steamwebhelper.exe", false);
                ProbeLauncher(lau, "Steam", new[] { "steamwebhelper" }, "Nothing", "steamwebhelper" + unit, false);
            }
        });
        Report("LAUNCHER", lau, fixtures.Length);

        // ---------- EXOSTENZA: dve jehly pred nabidkou helperu ----------
        var exo = new Tally();
        Type infoType = _core.GetType("SpankyhoOptimizer.Services.GpuDriverInfo", true);
        var gpus = new (string Name, string Vendor)[]
        {
            ("NVIDIA GeForce RTX 4070", "NVIDIA"), ("RTX 3060 Laptop GPU", "nvidia"),
            ("NVIDIA GeForce GTX 1660", "NVIDIA"), ("Radeon RX 7800 XT", "AMD"),
            ("Arc A770 Graphics", "Intel"), ("\u017fTX", "NVIDIA"),
            ("NVIDIA GeForce RTX 5090 \u2013 Founders \u00c9dition", "NVIDIA"),
            ("", "NVIDIA"), ("RTX", "NVIDIA"),
        };
        Section("EXOSTENZA", delegate
        {
            foreach (var g in gpus)
            {
                bool oracle = ExostenzaOracle(g.Vendor, g.Name);
                int raw = ExostenzaExport(g.Vendor, g.Name);
                object instance = Activator.CreateInstance(infoType, g.Name, g.Vendor, "raw", "display", null);
                bool wired = (bool)_exostenzaWired.Invoke(null, new object[] { instance });
                exo.Compared++;
                if (raw >= 0 && (raw != 0) != oracle) Diff(exo, "EXOSTENZA", g.Vendor + "/" + g.Name, g.Name, oracle, raw, wired);
                if (wired != oracle) Diff(exo, "WIRED-EXOSTENZA", g.Vendor + "/" + g.Name, g.Name, oracle, raw, wired);
                if (raw < 0) exo.DeclinedExport++;
            }
        });
        Report("EXOSTENZA", exo, gpus.Length);

        // ---------- Timing: poradi velikosti, ne slib ----------
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++)
            foreach (var f in fixtures.Take(9))
                LauncherOracle(f.L, f.N, f.E, f.C);
        long oracleMs = sw.ElapsedMilliseconds;
        sw.Restart();
        for (int i = 0; i < 2000; i++)
            foreach (var f in fixtures.Take(9))
                _launcherWired.Invoke(null, new object[] { f.L, f.N, f.E, f.C });
        long wiredMs = sw.ElapsedMilliseconds;
        sw.Restart();
        for (int i = 0; i < 2000; i++)
            foreach (var f in fixtures.Take(9))
                LauncherExport(f.L, string.Join("\n", f.N), f.E, f.C);
        long exportMs = sw.ElapsedMilliseconds;
        Line($"TIMING oracle={oracleMs}ms wired={wiredMs}ms export={exportMs}ms (18 000 verdiktu kazdy)");

        Line($"TOTAL_DIFFERENCES {usb.Diff + man.Diff + lau.Diff + exo.Diff}");
        if (usb.Diff + man.Diff + lau.Diff + exo.Diff != 0)
            Line("POZOR rozdil mezi enginy - vypis vyse");
        return Out.ToString();
    }

    private static void ProbeBus(Tally t, string id)
    {
        LastInput = id;
        bool oracle;
        int raw;
        (bool answered, bool value) facade;
        try { oracle = BusOracle(id); } catch (Exception e) { throw new InvalidOperationException("USB oracle", e); }
        try { raw = BusExport(id); } catch (Exception e) { throw new InvalidOperationException("USB export", e); }
        try { facade = Facade(_facadeBus, id); } catch (Exception e) { throw new InvalidOperationException("USB facade", e); }
        bool wired = facade.answered ? facade.value : oracle; // fallback uvnitř RemoveAsync je týž regex
        bool declineExpected = id.Contains('\0');
        t.Compared++;
        if (raw >= 0 && (raw != 0) != oracle) Diff(t, "USB", "bus", id, oracle, raw, wired);
        if (wired != oracle) Diff(t, "WIRED-USB", "bus", id, oracle, raw, wired);
        if (!facade.answered && !declineExpected) Diff(t, "FACADE-DECLINED", "bus", id, oracle, raw, wired);
        if (raw < 0) t.DeclinedExport++;
        if (!facade.answered) t.DeclinedFacade++;
    }

    private static void ProbeLauncher(Tally t, string launcher, string[] names, string entry, string command, bool declineExpected)
    {
        bool oracle = LauncherOracle(launcher, names, entry, command);
        string blob = string.Join("\n", names);
        int raw = LauncherExport(launcher, blob, entry, command);
        (bool answered, bool value) = Facade(_facadeLauncher, launcher, blob, entry, command);
        bool wired = (bool)_launcherWired.Invoke(null, new object[] { launcher, names, entry, command });
        bool declineExplained = declineExpected
            || launcher.Contains('\0') || entry.Contains('\0') || command.Contains('\0')
            || names.Any(n => n is null || n.Contains('\0') || n.Contains('\n'))
            || launcher.Length > ReadLimit || blob.Length > ReadLimit
            || entry.Length > ReadLimit || command.Length > ReadLimit;
        t.Compared++;
        if (answered && value != oracle) Diff(t, "FACADE-LAUNCHER", entry, command, oracle, raw, wired);
        if (!answered && !declineExplained) Diff(t, "FACADE-DECLINED", entry, command, oracle, raw, wired);
        if (wired != oracle) Diff(t, "WIRED-LAUNCHER", entry, command, oracle, raw, wired);
        if (raw < 0) t.DeclinedExport++;
        if (!answered) t.DeclinedFacade++;
    }

    private static string LastInput = "";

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
        Line($"{name} srovnano={t.Compared} korpus={corpusSize} diffs={t.Diff} export_-1={t.DeclinedExport} wrapper_odmitl={t.DeclinedFacade}");
        foreach (string note in t.Notes) Line("  " + note);
    }
}
'@

$compiled = $source.Replace('__DLL__', $dllPath.Replace('\', '\\'))
Add-Type -TypeDefinition $compiled -Language CSharp -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null
[GuardsProbe]::Core = $coreDll

$output = [GuardsProbe]::Run()
Write-Output $output

$markers = @(
    'ABI 0x000D4100',
    'WIRED StartupMatches',
    'USB srovnano=\d+ korpus=\d+ diffs=0',
    'MANIFEST srovnano=\d+ korpus=\d+ diffs=0',
    'LAUNCHER srovnano=\d+ korpus=\d+ diffs=0',
    'EXOSTENZA srovnano=\d+ korpus=\d+ diffs=0',
    'USB_SWEEP jednotek=65536 tvaru=4 bez_rozdilu=True',
    'TOTAL_DIFFERENCES 0'
)
foreach ($marker in $markers) {
    if ($output -notmatch $marker) {
        throw "Sonda neohlásila '$marker'"
    }
}
if ($output -match '  DIFF |POZOR') { throw 'Sonda našla rozdil.' }
Write-Output 'PROBE_ARGUMENT_GUARDS_OK'
