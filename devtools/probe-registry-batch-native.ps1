param([int]$Repeats = 9)
$ErrorActionPreference = 'Stop'

# Uzavreno merenim: davkove cteni cistych registry se do teto vlny nezapojilo.
#
# Export spanky_read_registry_values_utf8 (ABI 0x000D7500) v jadre uz exists a
# vola ho RustNativeCore.TryReadRegistryValues. Candidate mista (InputLatency,
# LegacyMultimedia, GameReady VC, six SettingSync groups, LocationExtras,
# PointerPrecision, Realtek PowerSettings) ale ctou jen 1-4 jmena jednoho klice.
#
# Sonda nad vyrobnimi tabulkami meri oba tvary a vypocita, jak by dopadla
# pripojena davkova cesta:
#   PARITA  - syrova bunka codecu musi souhlasit s totim, co vraci managed cteni
#             (Sonde overuje i druzly, ktery managed GetValue meni na null.)
#   RYCHLOST- stara cesta versus davkovy dotet, nejlepe z N, vcetne alokaci.
#
# Vysledek 2026-12-01: parita drzi (22/22 skupin), rychlost NE.
#   delegat (ferova varianta bez reflektivniho dispatche):
#     0,240 ms proti 0,288 ms = 0,83x, 14 752 B proti 21 576 B
#   reflektivni tvar s cache PropertyInfo:
#     0,221 ms proti 0,417 ms = 0,53x, 15 264 B proti 37 280 B
# Oba tvary jsou pod 1,0, davka neurychluje ani v tom lepsim pripade. Pricina:
# rozkodovani snapshotu (Split + parse na bunku) stoji vic nez usetrene
# RegQueryValueExW, protoze skupiny maji jen 1-4 jmena.
# Davka se proto nezapojila; uchovavame sondu jako dukaz, at se kandidata
# neotevira bez noveho mereni. Sonda je jen cita, nezapisuje.
#
# Navic sonda nasila realny hazard pro budouci Exact wrapper: kind 9
# (REG_PREFERRED_NODE, HKLM\SYSTEM\CurrentControlSet\Control\Configuration
# Data) vraci managed GetValue jako null, codec ale odpovi OTHER9. Labele i
# verdikt VC++ by se zmenily. Wrapper musi kind 9 povolit jen jako absent.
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

# Jadro musi byt nactene podle base name driv, nez facade vola svuj DllImport.
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$source = @'
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

public static class RegBatchProbe
{
    public static string Core = string.Empty;

    // Instance i staticke cleny: bez BindingFlags.Instance by refleksi
    // preskočila vlastnosti zaznamu (KeyPresent, Item1) a sonda by lala.
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static |
                             BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly _asm = null!;
    static Type _facade = null!;
    static MethodInfo _values = null!;

    // Vlastnosti zaznamu se resi refleksi, ale vyhledavani musi zustat mimo
    // casovany smycovy usek – jinak by sonda merala metadata, ne produkci.
    static PropertyInfo _pKeyPresent = null!, _pValues = null!, _pPresent = null!,
        _pKind = null!, _pValue = null!;

    public static void Init()
    {
        _asm = Assembly.LoadFrom(Core);
        _facade = _asm.GetType("SpankyhoOptimizer.Services.RustNativeCore", true)
            ?? throw new InvalidOperationException("RustNativeCore chybi");
        _values = _facade.GetMethod("TryReadRegistryValues", All)
            ?? throw new InvalidOperationException("TryReadRegistryValues chybi");
        Type snapshot = _asm.GetType("SpankyhoOptimizer.Services.RustNativeCore+RegistryValuesSnapshot", true)
            ?? throw new InvalidOperationException("RegistryValuesSnapshot chybi");
        Type reading = _asm.GetType("SpankyhoOptimizer.Services.RustNativeCore+RegistryValueReading", true)
            ?? throw new InvalidOperationException("RegistryValueReading chybi");
        _pKeyPresent = snapshot.GetProperty("KeyPresent", All)!;
        _pValues = snapshot.GetProperty("Values", All)!;
        _pPresent = reading.GetProperty("Present", All)!;
        _pKind = reading.GetProperty("Kind", All)!;
        _pValue = reading.GetProperty("Value", All)!;
    }

    public static string FacadeState()
    {
        object? avail = _facade.GetProperty("IsAvailable", All)?.GetValue(null);
        object? ver = _facade.GetProperty("Version", All)?.GetValue(null);
        return "IsAvailable=" + avail + " Version=0x" + string.Format(CultureInfo.InvariantCulture, "{0:X}", ver);
    }

    // ---- kanonicky verdikt -------------------------------------------------
    // Codec cisluje druzly syrovymi REG_* hodnotami, managed enum se lisi u
    // QWordu (11 versus 6), proto obe strany mapuji na stejne tokeny.
    static string NativeKind(int rawKind) => rawKind switch
    {
        0 => "NONE", 1 => "SZ", 2 => "EXPAND", 3 => "BIN", 4 => "DWORD",
        6 => "LINK", 7 => "MULTISZ", 11 => "QWORD",
        _ => "OTHER" + rawKind,
    };

    static string ManagedKind(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => "SZ",
        RegistryValueKind.ExpandString => "EXPAND",
        RegistryValueKind.Binary => "BIN",
        RegistryValueKind.DWord => "DWORD",
        RegistryValueKind.MultiString => "MULTISZ",
        RegistryValueKind.QWord => "QWORD",
        RegistryValueKind.None => "NONE",
        _ => "OTHER" + (int)kind,
    };

    static string Render(object? value) => value switch
    {
        null => "~",
        byte[] bytes => "x" + Convert.ToHexString(bytes),
        string[] texts => string.Join("\u001f", texts),
        _ => value.ToString() ?? "~",
    };

    sealed class Cell
    {
        public bool Answered;
        public bool Present;
        public int Kind;
        public object? Value;
        public string Text = "";
    }

    static List<Cell> NativeCells(string path, string[] names, RegistryHive hive)
    {
        object? boxed = _values.Invoke(null, new object?[]
            { hive, RegistryView.Registry64, path, names.ToList() });
        var cells = new List<Cell>();
        if (boxed is null) { cells.Add(new Cell { Answered = false }); return cells; }
        object? present = _pKeyPresent.GetValue(boxed);
        object? values = _pValues.GetValue(boxed);
        if (present is not true || values is null)
            return names.Select(_ => new Cell { Answered = true, Present = false }).ToList();
        foreach (object reading in (IList)values)
        {
            bool has = (bool)_pPresent.GetValue(reading)!;
            int kind = has ? (int)_pKind.GetValue(reading)! : 0;
            object? value = has ? _pValue.GetValue(reading) : null;
            cells.Add(new Cell
            {
                Answered = true,
                Present = has,
                Kind = kind,
                Value = value,
                Text = has ? NativeKind(kind) + ":" + Render(value) : "-",
            });
        }
        return cells;
    }

    static List<Cell> ManagedCells(string path, string[] names, RegistryHive hive, bool doNotExpand)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(path, writable: false);
        if (key is null)
            return names.Select(_ => new Cell { Answered = true, Present = false }).ToList();
        var cells = new List<Cell>();
        foreach (string name in names)
        {
            object? value = doNotExpand
                ? key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                : key.GetValue(name);
            cells.Add(new Cell
            {
                Answered = true,
                Present = value is not null,
                Kind = value is null ? 0 : (int)key.GetValueKind(name),
                Value = value,
                Text = value is null ? "-" : ManagedKind(key.GetValueKind(name)) + ":" + Render(value),
            });
        }
        return cells;
    }

    static string Show(List<Cell> cells) => string.Join("|", cells.Select(c =>
        !c.Answered ? "nv" : c.Present ? c.Text : "-"));

    // ---- stara (aktualne vydana) tela ---------------------------------------
    // Presne ty tvary, ktere v produkci zustaly: jeden open na klic a na kazde
    // jmeno dotaz na hodnotu, u druzly jeste dotaz na typ.
    static bool OldAllDwords(RegistryHive hive, string path, string[] names, long expected)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(path, writable: false);
        if (key is null) return false;
        foreach (string name in names)
        {
            object? value = key.GetValue(name);
            if (value is null || key.GetValueKind(name) != RegistryValueKind.DWord ||
                Convert.ToInt64(value) != expected)
                return false;
        }
        return true;
    }

    static bool OldAllStrings(RegistryHive hive, string path, string[] names, string expected)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(path, writable: false);
        if (key is null) return false;
        foreach (string name in names)
        {
            object? observed = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (observed is not string text ||
                key.GetValueKind(name) != RegistryValueKind.String ||
                !string.Equals(text, expected, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    static bool OldAllTexts(RegistryHive hive, string path, string[] names, string expected)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(path, writable: false);
        return key is not null && names.All(name =>
            string.Equals(key.GetValue(name)?.ToString(), expected, StringComparison.Ordinal));
    }

    // ---- jak by dopadla pripojena davkova cesta -----------------------------
    // Pravidla wrapperu, ktera sonda navrhovala: textovy tvar odpousti jen
    // druzly, jejichz managed text codec vraci stejne (SZ, DWORD, LINK, QWORD);
    // presny tvar odpousti i binarni a vicoradkove, ale ne EXPAND_SZ, jehoiz
    // managed cteni rozbaluje.
    static readonly int[] TextKinds = { 1, 4, 6, 11 };

    // Odmitne-li jadro, produkce by sla overene managed cteni – proto helper
    // v tomve vraci verdikt stareho tela nad tymiz klicem, ne vlastni dohad.
    static bool NativeAllDwords(Group g, List<Cell> cells)
    {
        if (!cells[0].Answered) return OldAllDwords(g.Hive, g.Path, g.Names, g.Dword);
        foreach (Cell cell in cells)
            if (!cell.Present || cell.Kind != 4 || Convert.ToInt64(cell.Value) != g.Dword) return false;
        return true;
    }

    static bool NativeAllStrings(Group g, List<Cell> cells)
    {
        if (!cells[0].Answered) return OldAllStrings(g.Hive, g.Path, g.Names, g.Text);
        foreach (Cell cell in cells)
            if (!cell.Present || cell.Kind != 1 || cell.Value is not string text ||
                !string.Equals(text, g.Text, StringComparison.Ordinal))
                return false;
        return true;
    }

    static bool NativeAllTexts(Group g, List<Cell> cells)
    {
        if (!cells[0].Answered) return OldAllTexts(g.Hive, g.Path, g.Names, g.Text);
        // Drzime se pravidla wrapperu: jmeno, jehoiz managed text codec nevraci,
        // davkovemu helperu odpovi – a celek precte stara cesta.
        if (cells.Any(c => c.Present && !TextKinds.Contains(c.Kind)))
            return OldAllTexts(g.Hive, g.Path, g.Names, g.Text);
        foreach (Cell cell in cells)
        {
            string? text = cell.Present ? cell.Value?.ToString() : null;
            if (!string.Equals(text, g.Text, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    // ---- tabulka vyrobnych skupin ------------------------------------------
    public sealed class Group
    {
        public string Label = "";
        public RegistryHive Hive;
        public string Path = "";
        public string[] Names = Array.Empty<string>();
        public string Mode = "dword";
        public long Dword;
        public string Text = "";
    }

    static Group New(string label, RegistryHive hive, string path, string[] names,
        string mode, long dword, string text) => new()
        { Label = label, Hive = hive, Path = path, Names = names, Mode = mode, Dword = dword, Text = text };

    public static List<Group> Groups()
    {
        var list = new List<Group>
        {
            New("mouse", RegistryHive.CurrentUser, @"Control Panel\Mouse",
                new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" }, "text", 0, "0"),
            New("keyboard", RegistryHive.CurrentUser, @"Control Panel\Keyboard",
                new[] { "KeyboardSpeed", "KeyboardDelay" }, "text", 0, "Nezjištěno"),
            New("profile", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
                new[] { "SystemResponsiveness", "NetworkThrottlingIndex" }, "dword", 20, ""),
            New("games", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                new[] { "GPU Priority", "Priority", "Scheduling Category", "SFIO Priority" }, "string", 0, "Medium"),
            New("vc-x64", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64",
                new[] { "Installed", "Version" }, "dword", 1, ""),
            New("vc-x86", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x86",
                new[] { "Installed", "Version" }, "dword", 1, ""),
            New("location", RegistryHive.LocalMachine,
                @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors",
                new[] { "DisableLocationScripting", "DisableWindowsLocationProvider" }, "dword", 1, ""),
            New("expandsz", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList",
                new[] { "ProfilesDirectory" }, "string", 0, "C:\\Users"),
            New("multisz", RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\Session Manager",
                new[] { "BootExecute" }, "dword", 0, ""),
        };
        foreach (string group in new[] { "Accessibility", "BrowserSettings", "Credentials",
                                         "Language", "Personalization", "Windows" })
            list.Add(New("sync-" + group, RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\SettingSync\Groups\" + group,
                new[] { "Enabled" }, "dword", 0, ""));
        list.AddRange(KindSamples());
        return list;
    }

    // Druhy, ktere na tomto pocitaci skutecne existuji: velky endian, QWord,
    // link ani resource listy nesmi zustat neoverene.
    static List<Group> KindSamples()
    {
        var groups = new List<Group>();
        var seen = new HashSet<RegistryValueKind>();
        var roots = new List<(RegistryHive Hive, string Path)>
        {
            (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control"),
            (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager"),
            (RegistryHive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0"),
            (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"),
            (RegistryHive.CurrentUser, @"Control Panel\Keyboard"),
            (RegistryHive.CurrentUser, @"Control Panel\Desktop"),
        };
        foreach ((RegistryHive hive, string path) in roots)
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(path, writable: false);
            if (key is null) continue;
            foreach (string name in key.GetValueNames())
            {
                RegistryValueKind kind;
                try { kind = key.GetValueKind(name); } catch { continue; }
                if (!seen.Add(kind)) continue;
                groups.Add(New("kind-" + kind, hive, path, new[] { name }, "text", 0, "\u0000never"));
                if (groups.Count >= 9) return groups;
            }
        }
        return groups;
    }
    // ---- nalez -------------------------------------------------------------
    public sealed class Finding
    {
        public string Group = "";
        public string Severity = "";
        public string Detail = "";
    }

    static bool Same(List<Cell> a, List<Cell> b) =>
        a.Count == b.Count && a.Zip(b, (x, y) => x.Present == y.Present &&
            (!x.Present || x.Text == y.Text)).All(x => x);

    public static List<Finding> Parity(Group g)
    {
        var findings = new List<Finding>();
        List<Cell> native = NativeCells(g.Path, g.Names, g.Hive);
        List<Cell> managed = ManagedCells(g.Path, g.Names, g.Hive, false);
        List<Cell> managedRaw = ManagedCells(g.Path, g.Names, g.Hive, true);
        bool answered = native[0].Answered;

        if (!answered)
        {
            findings.Add(new Finding { Group = g.Label, Severity = "FALLBACK",
                Detail = "jadro neodpovědělo, řídí managed čtení" });
        }
        else
        {
            for (int i = 0; i < g.Names.Length; i++)
            {
                if (native[i].Present == managed[i].Present &&
                    (!native[i].Present || native[i].Text == managed[i].Text))
                    continue;
                findings.Add(new Finding { Group = g.Label, Severity = "INFO",
                    Detail = g.Names[i] + ": native=" + (native[i].Present ? native[i].Text : "-") +
                             " managed=" + (managed[i].Present ? managed[i].Text : "-") +
                             " raw=" + (managedRaw[i].Present ? managedRaw[i].Text : "-") +
                             " textHelper=" + (TextKinds.Contains(native[i].Kind) ? "odpověděl" : "odmítl") });
            }
            // Codec umi vyresit i druhy, ktere managed GetValue meni na null
            // (REG_PREFERRED_NODE a podobne). Presny tvar nad nimi musi odmitnout,
            // jinak by volajici dostal jiny stitek nez pred portem.
            if (managed.Select((c, i) => !c.Present && i < native.Count && native[i].Present).Any(x => x))
                findings.Add(new Finding { Group = g.Label, Severity = "HAZARD",
                    Detail = "codec odpověděl tam, kde managed vrací null: " + Show(native) });
        }

        // Skutečna garante: verdikt pripojene davkove cesty se rovná starému tělu.
        bool prod = g.Mode switch
        {
            "text" => NativeAllTexts(g, native),
            "string" => NativeAllStrings(g, native),
            _ => NativeAllDwords(g, native),
        };
        bool old = g.Mode switch
        {
            "text" => OldAllTexts(g.Hive, g.Path, g.Names, g.Text),
            "string" => OldAllStrings(g.Hive, g.Path, g.Names, g.Text),
            _ => OldAllDwords(g.Hive, g.Path, g.Names, g.Dword),
        };
        if (prod != old)
            findings.Add(new Finding { Group = g.Label, Severity = "FAIL",
                Detail = "verdikt: batch=" + prod + " stará cesta=" + old +
                         " native=" + Show(native) + " managed=" + Show(managed) });
        else if (!findings.Any(f => f.Severity == "INFO"))
            findings.Add(new Finding { Group = g.Label, Severity = "OK",
                Detail = "verdikt " + prod + ", buňky " + Show(native) + " = " + Show(managed) });
        return findings;
    }

    // ---- měření -------------------------------------------------------------
    static int OldOnce(Group g) => g.Mode switch
    {
        "text" => OldAllTexts(g.Hive, g.Path, g.Names, g.Text) ? 1 : 0,
        "string" => OldAllStrings(g.Hive, g.Path, g.Names, g.Text) ? 1 : 0,
        _ => OldAllDwords(g.Hive, g.Path, g.Names, g.Dword) ? 1 : 0,
    };

    static int BatchOnce(Group g)
    {
        List<Cell> cells = NativeCells(g.Path, g.Names, g.Hive);
        return g.Mode switch
        {
            "text" => NativeAllTexts(g, cells) ? 1 : 0,
            "string" => NativeAllStrings(g, cells) ? 1 : 0,
            _ => NativeAllDwords(g, cells) ? 1 : 0,
        };
    }

    static (double, long) BestOf(Group g, int repeats, bool batch)
    {
        double bestMs = double.MaxValue;
        long atBest = 0;
        for (int r = 0; r < repeats; r++)
        {
            long before = GC.GetTotalAllocatedBytes(true);
            var sw = Stopwatch.StartNew();
            int sink = batch ? BatchOnce(g) : OldOnce(g);
            sw.Stop();
            if (sink < 0) continue;
            if (sw.Elapsed.TotalMilliseconds < bestMs)
            {
                bestMs = sw.Elapsed.TotalMilliseconds;
                atBest = GC.GetTotalAllocatedBytes(true) - before;
            }
        }
        return (bestMs, atBest);
    }

    public static List<string> Measure(List<Group> groups, int repeats)
    {
        var rows = new List<string>();
        double oldTotal = 0, newTotal = 0;
        long oldAllocTotal = 0, newAllocTotal = 0;
        foreach (Group g in groups)
        {
            for (int i = 0; i < 3; i++) { OldOnce(g); BatchOnce(g); }
            (double oldMs, long oldAlloc) = BestOf(g, repeats, batch: false);
            (double newMs, long newAlloc) = BestOf(g, repeats, batch: true);
            oldTotal += oldMs; newTotal += newMs;
            oldAllocTotal += oldAlloc; newAllocTotal += newAlloc;
            rows.Add(g.Label.PadRight(20) +
                "stará=" + Ms(oldMs) + " ms  davka=" + Ms(newMs) + " ms  ratio=" +
                (oldMs / Math.Max(newMs, 0.0001)).ToString("0.00", CultureInfo.InvariantCulture) +
                "  alloc " + oldAlloc.ToString("N0", CultureInfo.InvariantCulture) + " -> " +
                newAlloc.ToString("N0", CultureInfo.InvariantCulture));
        }
        rows.Add("CELKEM".PadRight(20) + "stará=" + Ms(oldTotal) + " ms  davka=" + Ms(newTotal) +
            " ms  ratio=" + (oldTotal / Math.Max(newTotal, 0.0001)).ToString("0.00", CultureInfo.InvariantCulture) +
            "  alloc=" + oldAllocTotal.ToString("N0", CultureInfo.InvariantCulture) + " -> " +
            newAllocTotal.ToString("N0", CultureInfo.InvariantCulture));
        return rows;
    }

    static string Ms(double value) => value.ToString("0.000", CultureInfo.InvariantCulture).PadLeft(7);
}
'@

Add-Type -Language CSharp -TypeDefinition $source -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null
[RegBatchProbe]::Core = $coreDll
[RegBatchProbe]::Init()

Write-Host "Core: $coreDll"
Write-Host "Facade: $([RegBatchProbe]::FacadeState())"
Write-Host ''
Write-Host '=== Parita davkoveho cteni versus vydana managed cesta ==='
$groups = [RegBatchProbe]::Groups()
$fail = 0
$hazard = 0
foreach ($g in $groups) {
    $findings = [RegBatchProbe]::Parity($g)
    $fails = @($findings | Where-Object { $_.Severity -eq 'FAIL' })
    $fail += $fails.Count
    $hazard += @($findings | Where-Object { $_.Severity -eq 'HAZARD' }).Count
    $label = if ($fails.Count) { 'FAIL    ' } else { 'OK      ' }
    Write-Host ("  $label " + $g.Label.PadRight(20) + ($findings | ForEach-Object { "[$($_.Severity)] $($_.Detail)" }) -join ' ')
}
Write-Host ''
Write-Host ("=== Měření (nejlepší z $Repeats, stará cesta versus dávka) ===")
[RegBatchProbe]::Measure($groups, $Repeats) | ForEach-Object { Write-Host "  $_" }
Write-Host ''
if ($fail -gt 0) { throw "Parita neprošla: $fail nálezů." }
Write-Host "UZAVRENO_MERENIM groups=$($groups.Count) hazard=$hazard"

