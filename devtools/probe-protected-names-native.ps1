$ErrorActionPreference = 'Stop'

# Dávka 102: tři tabulky jmen, které hlídá mazání, odpovídá jádro.
#
# Jména chráněných cache adresářů (`SafeTempCleanupService`), komponent, které
# build 26100 odebral (`WindowsComponentCatalogPolicy`), a dvou kořenů, které si
# startup cleanup smí vzít na sebe (`DataRootCleanupService`). Portuje je zákon z
# dávek 93 a 98-101: tabulka, jejíž omyl ve svolující straně smaže data, musí
# být fail-closed.
#
# Jednotkou parity je jeden verdikt nad jedním textem. Nad týmiž vstupy běží tři
# implementace:
#   Oracle   = managed pravidla přesně tak, jak stála před portem - včetně
#              `Path.GetFileName` / `TrimEndingDirectorySeparator` u cache jmen a
#              včetně `build >= 26100`, které u odstrojených komponent zůstalo
#              volajícímu;
#   Wired    = produkční `IsProtectedCacheDirectoryName`, `IsRetired`,
#              `LegacyRootNameIsRecognized` a `IsRecognizedLegacyRoot` - tedy
#              cesta už native-first s nedotčeným managed fallbackem;
#   Answered = `RustNativeCore.TryRead*`, která říká, zda o vstup se jádro
#              postaralo. Bez ní by sonda prošla i nad jádrem, které tam není.
#              U cache se ptá na totéž co produkce, tedy na jméno vyňaté z cesty.
#
# Sekce TABLE diffuje samotné tabulky: jádro musí přijmout právě těch 16 jmen a
# zamítnout každou jejich mutaci. Sekce FILES pak běží přes skutečné adresáře,
# protože u kořenu rozhoduje i to, zda existuje, zda je reparse point a zda je
# prázdný - to žádná textová odpověď nenahradí. Sekce GUARD měří, na čem stojí
# ASCII brána: `fold_unit` skládá dlouhé s na S a tečkované i na I, managed
# `OrdinalIgnoreCase` ne. Žádná jednotka nad U+007F se přesto nesrovná s žádným
# ASCII znakem, který tyto tabulky používají - a proto brána nic nezadržuje. To
# se neměří příkladem, ale sweepingem přes celý BMP nad jehlami vlastních tabulek.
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

# Sonda nemeni system: zakládá a maže jen vlastni scratch pod %TEMP%.
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

public static class NamesProbe
{
    public static string Core;

    private const string Dll = "__DLL__";
    private const int ToolLimit = 1048575;

    private static readonly char Sep = Path.DirectorySeparatorChar;

    // Kopie tabulek presne ve tvaru, v jakem staly v produkcnim kodu pred portem.
    private static readonly string[] CacheNames =
    {
        "ShaderCache", "GPUCache", "D3DSCache", "DXCache", "GLCache",
        "NV_Cache", "DawnCache", "GrShaderCache", "Code Cache"
    };
    private static readonly string[] RetiredNames =
    {
        "AJRouter", "SharedRealitySvc", "spectrum",
        "perceptionsimulation", "MixedRealityOpenXRSvc"
    };
    private static readonly string[] LegacyNames =
    {
        "SpankyhoOptimizerLegacy", "SpankyhoOptimizerOld"
    };

    private static MethodInfo _cache, _retired, _legacyName, _legacyRoot;
    private static MethodInfo _tryCache, _tryRetired, _tryLegacy;

    private static int _differences, _answers, _declines, _accepted, _refused;
    private static readonly List<string> _report = new List<string>();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, EntryPoint = "spanky_temp_cache_directory_is_protected", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CachePtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_service_component_is_retired", CallingConvention = CallingConvention.Cdecl)]
    private static extern int RetiredPtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_legacy_root_name_is_recognized", CallingConvention = CallingConvention.Cdecl)]
    private static extern int LegacyPtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_temp_cache_directory_is_protected", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int CacheExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_service_component_is_retired", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int RetiredExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_legacy_root_name_is_recognized", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int LegacyExport(string text);

    public static string Run()
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        var core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type temp = core.GetType("SpankyhoOptimizer.Services.SafeTempCleanupService", true);
        Type catalog = core.GetType("SpankyhoOptimizer.Services.WindowsComponentCatalogPolicy", true);
        Type dataRoot = core.GetType("SpankyhoOptimizer.Services.DataRootCleanupService", true);
        Type facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);

        _cache = temp.GetMethod("IsProtectedCacheDirectoryName", All);
        _retired = catalog.GetMethod("IsRetired", All);
        _legacyName = dataRoot.GetMethod("LegacyRootNameIsRecognized", All);
        _legacyRoot = dataRoot.GetMethod("IsRecognizedLegacyRoot", All);
        _tryCache = facade.GetMethod("TryReadTempCacheDirectoryIsProtected", All);
        _tryRetired = facade.GetMethod("TryReadServiceComponentIsRetired", All);
        _tryLegacy = facade.GetMethod("TryReadLegacyRootNameIsRecognized", All);
        Line("WIRED IsProtectedCacheDirectoryName / IsRetired / LegacyRootNameIsRecognized / IsRecognizedLegacyRoot");

        Classify("CACHE", CacheCorpus(),
            delegate (string t) { return (bool)_cache.Invoke(null, new object[] { t }); },
            CacheOracle, _tryCache);

        // Build brana zustava volajicimu, proto tabela bezí celou matici staveb.
        foreach (int build in new[] { 22000, 26099, 26100, 26300 })
        {
            int captured = build;
            Classify("RETIRED-" + captured, RetiredCorpus(),
                delegate (string t) { return (bool)_retired.Invoke(null, new object[] { t, captured }); },
                delegate (string t) { return RetiredOracle(t, captured); }, _tryRetired);
        }

        Classify("LEGACY", LegacyCorpus(),
            delegate (string t) { return (bool)_legacyName.Invoke(null, new object[] { t }); },
            LegacyOracle, _tryLegacy);

        TableDiff();
        FileSystemProbe();
        Guards();
        Timings();

        Line("ANSWERS core=" + _answers + " declined=" + _declines);
        Line("VERDICTS accepted=" + _accepted + " rejected=" + _refused);
        Line("TOTAL_DIFFERENCES " + _differences);
        bool meaningful = _differences == 0 && _accepted > 0 && _refused > 0 &&
            _answers > 0 && _declines > 0;
        Line(meaningful ? "PARITY_OK" : "PARITY_FAIL differences=" + _differences +
            " accepted=" + _accepted + " refused=" + _refused +
            " answers=" + _answers + " declines=" + _declines);
        return string.Join(Environment.NewLine, _report);
    }

    /// To, na co se produkce ptá jádra: u cache je to jméno vyňaté z cesty.
    private static string CoreText(string label, string text) =>
        label == "CACHE" ? Path.GetFileName(Path.TrimEndingDirectorySeparator(text)) : text;

    private static int CoreDirect(string label, string text)
    {
        string name = CoreText(label, text);
        return label == "CACHE" ? CacheExport(name) :
            label.StartsWith("RETIRED") ? RetiredExport(name) : LegacyExport(name);
    }

    private static void Classify(string label, List<string> corpus, Func<string, bool> wired,
        Func<string, bool> oracle, MethodInfo tryRead)
    {
        int diffs = 0, acc = 0, rej = 0, ans = 0, dec = 0;
        foreach (string text in corpus)
        {
            bool w = wired(text), o = oracle(text);
            bool a = Answered(tryRead, CoreText(label, text));
            if (a) ans++; else dec++;
            if (w) acc++; else rej++;
            if (w != o)
            {
                diffs++;
                if (diffs <= 6)
                    Line("  DIFF " + label + " " + Show(text) + " wired=" + w + " oracle=" + o + " answered=" + a);
            }
        }
        Line(label + " corpus=" + corpus.Count + " accepted=" + acc + " rejected=" + rej +
            " answered=" + ans + " declined=" + dec + " differences=" + diffs);
        _differences += diffs; _accepted += acc; _refused += rej; _answers += ans; _declines += dec;
    }

    private static bool Answered(MethodInfo tryRead, string text)
    {
        object[] args = { text, false };
        return (bool)tryRead.Invoke(null, args);
    }

    // ---------- korpusy ----------

    private const string TempScope = @"C:\Users\tester\AppData\Local\Temp\SpankyOptimizer\cache";

    private static string Under(string name)
    {
        if (name == null) return null;
        return name.Length == 0 ? TempScope + Sep : TempScope + Sep + name;
    }

    private static List<string> CacheCorpus()
    {
        var list = new List<string>();
        foreach (string name in CacheNames)
            foreach (string variant in Spellings(name))
                list.Add(Under(variant));
        list.AddRange(new[]
        {
            Under(""), Under(" "), TempScope + Sep, TempScope + Sep + Sep,
            Under("Cache"), Under("shader"), Under("ShaderCache "), Under(" ShaderCache"),
            Under("Shader.Caches"), Under("Code  Cache"), Under("Code_Cache"),
            Under("CodeCache"), Under("GPUCache2"), Under("D3DS_cache"),
            Under("GrShaderCache\\"), Under("ShaderCache" + Sep + "inner"),
            Under("\u017FhaderCache"), Under("Code \u017Fache"), Under("\u0160"),
            Under("GL\u0130Cache"), Under("DawnCache\U0001D42B"),
            Under("SpankyhoOptimize\U0001D42BLegacy"), Under("Shader\u0000Cache"),
            Under(new string('a', ToolLimit)), Under(new string('a', ToolLimit + 1)),
            Under("AJRouter"), Under("SpankyhoOptimizerOld")
        });
        return list;
    }

    private static List<string> RetiredCorpus()
    {
        var list = new List<string>();
        foreach (string name in RetiredNames)
            foreach (string variant in Spellings(name))
                list.Add(variant);
        list.AddRange(new[]
        {
            "", " ", "AJRouter2", "AJ Router", "ajrouter ", "Spectrum+", "spectrum ",
            "mixedrealityopenxr", "MixedRealityOpenXRSvc2", "perception simulat\u0131on",
            "perception simulatio\u00A0n", "AJRouter\u0000", "Cache",
            "\u017Fpectrum", "\u0130conService", "MixedRealityOpenXRSvc\U0001D42B",
            new string('a', ToolLimit), new string('a', ToolLimit + 1)
        });
        return list;
    }

    private static List<string> LegacyCorpus()
    {
        var list = new List<string>();
        foreach (string name in LegacyNames)
            foreach (string variant in Spellings(name))
                list.Add(variant);
        list.AddRange(new[]
        {
            "", " ", "SpankyhoOptimizer", "SpankyhoOptimizerLegacy2",
            "SpankyhoOptimizerOlder", "Old", "Legacy", "SpankyhoOptimizerOld ",
            " SpankyhoOptimizerLegacy", "SpankyhoOptimizer\u0000Legacy",
            "SpankyhoOptimize\U0001D42BLegacy", "\u017FpankyhoOptimizerLegacy",
            new string('a', ToolLimit), new string('a', ToolLimit + 1), "ShaderCache"
        });
        return list;
    }

    private static IEnumerable<string> Spellings(string name)
    {
        yield return name;
        yield return name.ToUpperInvariant();
        yield return name.ToLowerInvariant();
    }

    // ---------- oracles: presne podoby pravidel pred portem ----------

    private static bool CacheOracle(string path)
    {
        ReadOnlySpan<char> name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Equals("ShaderCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GPUCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("D3DSCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("DXCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GLCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("NV_Cache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("DawnCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GrShaderCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Code Cache", StringComparison.OrdinalIgnoreCase);
    }

    private static bool RetiredOracle(string name, int build) =>
        build >= 26100 &&
        (name.Equals("AJRouter", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("SharedRealitySvc", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("spectrum", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("perceptionsimulation", StringComparison.OrdinalIgnoreCase) ||
         name.Equals("MixedRealityOpenXRSvc", StringComparison.OrdinalIgnoreCase));

    private static bool LegacyOracle(string name) =>
        string.Equals(name, "SpankyhoOptimizerLegacy", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "SpankyhoOptimizerOld", StringComparison.OrdinalIgnoreCase);

    // ---------- TABLE: diffuje samotne tabulky, ne jen korpus ----------

    private static bool InTable(string name, string[] table)
    {
        foreach (string entry in table)
            if (name.Equals(entry, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// Jméno, na se produkce ptá jádra: u cache je to složka vyňatá z cesty.
    private static string AskedName(string label, string candidate) =>
        label == "CACHE" ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Under(candidate)))
                         : candidate;

    private static void TableDiff()
    {
        int entries = 0, entriesAccepted = 0, mutations = 0, mutationsAccepted = 0;
        int declined = 0, diffs = 0;
        foreach (string[] table in new[] { CacheNames, RetiredNames, LegacyNames })
        {
            string label = table == CacheNames ? "CACHE" :
                table == RetiredNames ? "RETIRED" : "LEGACY";

            foreach (string entry in table)
            {
                entries++;
                if (CoreDirect(label, entry) == 1) entriesAccepted++; else declined++;
            }

            var candidates = new List<string>();
            foreach (string entry in table) candidates.AddRange(Mutations(entry));
            foreach (string candidate in candidates)
            {
                string asked = AskedName(label, candidate);
                // Mutace, ktera je sama clenem jineho tvaru teze tabulky, neni
                // zamitnuti; tu z poctu necpeme, at cislo odpovida skutecnosti.
                if (asked.Length == 0 || InTable(asked, table)) continue;
                int answer = CoreDirect(label, asked);
                bool wired = label == "CACHE"
                    ? (bool)_cache.Invoke(null, new object[] { Under(candidate) })
                    : label == "RETIRED"
                        ? (bool)_retired.Invoke(null, new object[] { candidate, 26300 })
                        : (bool)_legacyName.Invoke(null, new object[] { candidate });
                mutations++;
                if (answer == 1) mutationsAccepted++;
                else if (answer < 0) declined++;
                if (wired != (answer == 1))
                {
                    diffs++;
                    if (diffs <= 8)
                        Line("  TABLE_DIFF " + Show(candidate) + " core=" + answer + " produkce=" + wired);
                }
            }
        }
        Line("TABLE clenu=" + entries + " jadro_prijal=" + entriesAccepted +
            " mutaci=" + mutations + " jadro_prijal_mutaci=" + mutationsAccepted +
            " bez_verdiktu=" + declined + " rozdilu_core_vs_produkcni_tabulka=" + diffs);
        _differences += diffs;
        if (entriesAccepted != CacheNames.Length + RetiredNames.Length + LegacyNames.Length ||
            mutationsAccepted != 0)
            Line("TABLE_POZOR jadro odpovedel jinak nez produkni tabela");
    }

    private static IEnumerable<string> Mutations(string entry)
    {
        return new List<string>
        {
            entry + "x", entry + " ", entry + Sep, " " + entry,
            entry.Replace(" ", "  "), entry.Replace(" ", "_"),
            entry.Substring(0, entry.Length - 1), entry.ToUpperInvariant() + "0",
            "x" + entry, entry.Replace("a", "o"), "\u017F" + entry.Substring(1),
            entry + "\U0001D42B"
        }.Concat(entry.Length > 3
            ? new[] { entry.Substring(0, 2) + "Z" + entry.Substring(3) }
            : Array.Empty<string>());
    }

    // ---------- FILES: to, co textova odpoved nenahradi ----------

    private static void FileSystemProbe()
    {
        string root = Path.Combine(Path.GetTempPath(), "spanky-names-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        int cases = 0, diffs = 0;
        try
        {
            string emptyLegacy = Path.Combine(root, "SpankyhoOptimizerLegacy");
            Directory.CreateDirectory(emptyLegacy);
            string emptyOld = Path.Combine(root, "SpankyhoOptimizerOld");
            Directory.CreateDirectory(emptyOld);

            string fullParent = Path.Combine(root, "full");
            Directory.CreateDirectory(fullParent);
            string notEmpty = Path.Combine(fullParent, "SpankyhoOptimizerLegacy");
            Directory.CreateDirectory(notEmpty);
            File.WriteAllText(Path.Combine(notEmpty, "user.txt"), "data");

            string foreignEmpty = Path.Combine(root, "WhateverElse");
            Directory.CreateDirectory(foreignEmpty);

            // Jméno z tabulky, ktery adresar ani neexistuje.
            string missing = Path.Combine(emptyOld, "SpankyhoOptimizerOld");

            // Reparse point se jménem z tabulky: adresar existuje, ale patri něčemu jinému.
            string linkParent = Path.Combine(root, "link");
            Directory.CreateDirectory(linkParent);
            string junction = Path.Combine(linkParent, "SpankyhoOptimizerLegacy");
            bool junctionMade = TryJunction(junction, emptyLegacy);

            var casesToTry = new List<string[]>
            {
                new[] { emptyLegacy, "SpankyhoOptimizerLegacy" },
                new[] { emptyOld, "SpankyhoOptimizerOld" },
                new[] { notEmpty, "SpankyhoOptimizerLegacy" },
                new[] { foreignEmpty, "WhateverElse" },
                new[] { missing, "SpankyhoOptimizerOld" },
            };
            if (junctionMade) casesToTry.Add(new[] { junction, "SpankyhoOptimizerLegacy" });

            foreach (string[] pair in casesToTry)
            {
                string path = pair[0], name = pair[1];
                bool wired = (bool)_legacyRoot.Invoke(null, new object[] { path, name });
                bool oracle = LegacyOracle(name) && DirectoryIsPlainAndEmpty(path);
                cases++;
                if (wired != oracle)
                {
                    diffs++;
                    Line("  FILES_DIFF " + Show(path) + " wired=" + wired + " oracle=" + oracle);
                }
            }
            Line("FILES pripadu=" + cases + " reparse_junction=" + junctionMade +
                " rozdilu=" + diffs + " (vlastni scratch pod %TEMP%, smazano)");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        _differences += diffs;
    }

    /// Totez co produkce, jen bez tabulky jmen: existuje, neni reparse, je prazdny.
    private static bool DirectoryIsPlainAndEmpty(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0 &&
                   !Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool TryJunction(string link, string target)
    {
        try
        {
            var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using Process process = Process.Start(start);
            if (process == null) return false;
            process.WaitForExit(5000);
            return process.HasExited && process.ExitCode == 0 &&
                   (new DirectoryInfo(link).Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch { return false; }
    }

    // ---------- GUARD: hranice, o nichz dokumentace tvrdi, ze platí ----------

    private static void Guards()
    {
        Line("GUARD null pointer (syrové exporty): cache=" + CachePtr(IntPtr.Zero) +
            " retired=" + RetiredPtr(IntPtr.Zero) + " legacy=" + LegacyPtr(IntPtr.Zero) +
            " (ocekava se -1, zadny verdikt)");

        // Text s vnitrni nulou facade odepre; verdikt musi zustat managed a stejny.
        var nulCases = new Dictionary<MethodInfo, string>
        {
            { _tryCache, "Shader\u0000Cache" },
            { _tryRetired, "AJRouter\u0000" },
            { _tryLegacy, "SpankyhoOptimizer\u0000Legacy" }
        };
        int declined = 0;
        foreach (KeyValuePair<MethodInfo, string> pair in nulCases)
            if (!Answered(pair.Key, pair.Value)) declined++;
        Line("GUARD_NUL declined=" + declined + "/" + nulCases.Count +
            " (vsechna musi odpovedet managed, ne jadro)");

        // Cetni strop: na hrani ci jadro odpovi, za hrani ne; verdikt je tak ci tak stejny.
        Line("GUARD_CEILING cache_na_hrane=" + Answered(_tryCache, new string('a', ToolLimit)) +
            " cache_za_stropem_odmitl=" + !Answered(_tryCache, new string('a', ToolLimit + 1)) +
            " retired_na_hrane=" + Answered(_tryRetired, new string('a', ToolLimit)) +
            " retired_za_stropem_odmitl=" + !Answered(_tryRetired, new string('a', ToolLimit + 1)) +
            " legacy_na_hrane=" + Answered(_tryLegacy, new string('a', ToolLimit)) +
            " legacy_za_stropem_odmitl=" + !Answered(_tryLegacy, new string('a', ToolLimit + 1)) +
            " verdikt_za_hranou_stale_managed=" +
            ((bool)_legacyName.Invoke(null, new object[] { new string('a', ToolLimit + 1) }) == false));

        // Tvrzeni modulu: OrdinalIgnoreCase neslozi zadnou jednotku >= U+0080 na
        // zadny ASCII znak, ktery by nektera ze tri tabulek pouzivala. Jehly jsou
        // jednotky, ktere tabulky skutine obsahuji, ne obmena abeceda.
        var needles = new List<string>();
        foreach (string[] table in new[] { CacheNames, RetiredNames, LegacyNames })
            foreach (string entry in table)
                foreach (char c in entry)
                {
                    string one = c.ToString();
                    if (c < 0x80 && !needles.Contains(one)) needles.Add(one);
                }
        var comparer = StringComparer.OrdinalIgnoreCase;
        int misleads = 0, checkedUnits = 0, thrown = 0;
        for (int cp = 0x80; cp <= 0xFFFF; cp++)
        {
            checkedUnits++;
            string probe = ((char)cp).ToString();
            try
            {
                foreach (string needle in needles)
                    if (comparer.Equals(probe, needle)) { misleads++; break; }
            }
            catch { thrown++; }
        }
        Line("SWEEP jehlou=" + needles.Count + " jednotek=" + checkedUnits +
            " vyjimek=" + thrown + " ascii_fold_would_mislead=" + misleads + " (ocekava se 0)");

        // Proc brana existuje: fold_unit sklada dlouhe s na S, managed compare ne.
        int substituted = 0, managedAgrees = 0;
        foreach (string entry in CacheNames.Concat(RetiredNames))
        {
            if (entry[0] != 'S' && entry[0] != 's') continue;
            substituted++;
            if (comparer.Equals("\u017F" + entry.Substring(1), entry)) managedAgrees++;
            if (CacheExport("\u017F" + entry.Substring(1)) == 1 ||
                RetiredExport("\u017F" + entry.Substring(1)) == 1)
                Line("  SWEEP_POZOR jadro prijalo " + Show(entry));
        }
        Line("GUARD dlouhé_s: prikladu=" + substituted + " managed_shoduje=" + managedAgrees +
            " (0 => jadro by nad U+017F lhalo, proto o nem mlci)");

        // Mimo BMP rozhoduje delka: dvounitovy surrogatovy par nema delku zadneho clenu.
        Line("GUARD astral: rovnost_s_ascii=" +
            comparer.Equals(char.ConvertFromUtf32(0x10400), "A"));
    }

    private static void Timings()
    {
        // Poctive: tohle je pokryti, ne zrychleni - FFI preprava jmena se meri.
        TimeRule("CACHE", CacheCorpus(), CacheOracle,
            t => (bool)_cache.Invoke(null, new object[] { t }), 200);
        TimeRule("RETIRED", RetiredCorpus(), t => RetiredOracle(t, 26300),
            t => (bool)_retired.Invoke(null, new object[] { t, 26300 }), 200);
        TimeRule("LEGACY", LegacyCorpus(), LegacyOracle,
            t => (bool)_legacyName.Invoke(null, new object[] { t }), 200);
    }

    private static void TimeRule(string label, List<string> corpus, Func<string, bool> oracle,
        Func<string, bool> wired, int repeat)
    {
        corpus.RemoveAll(t => t != null && t.Length > 100_000);
        long units = corpus.Count * (long)repeat;
        var watch = Stopwatch.StartNew();
        for (int r = 0; r < repeat; r++) foreach (string t in corpus) oracle(t);
        double managed = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        for (int r = 0; r < repeat; r++) foreach (string t in corpus) wired(t);
        double nativeFirst = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        for (int r = 0; r < repeat; r++) foreach (string t in corpus) _ = CoreDirect(label, t);
        double coreOnly = watch.Elapsed.TotalMilliseconds;
        watch.Stop();
        Line("TIMING " + label + " corpus=" + corpus.Count + "x" + repeat +
            " celkem managed=" + Ms(managed) + "ms via-reflection-produkce=" + Ms(nativeFirst) +
            "ms primy_export=" + Ms(coreOnly) + "ms");
        Line("       na verdikt managed=" + (1000.0 * managed / units).ToString("0.00") +
            "us primy_export=" + (1000.0 * coreOnly / units).ToString("0.00") + "us (pomer " +
            (managed / coreOnly).ToString("0.00") + "x) produkce_via_reflection=" +
            (1000.0 * nativeFirst / units).ToString("0.00") + "us");
    }

    private static string Ms(double ms) => ms.ToString("0.000");

    private static string Show(string text)
    {
        if (text == null) return "<null>";
        if (text.Length > 30) return "\"" + text[(text.Length - 20)..] + "\" (delka " + text.Length + ")";
        return "\"" + text.Replace("\r", "\\r").Replace("\n", "\\n")
                          .Replace("\0", "\\0").Replace("\"", "'") + "\"";
    }

    private static void Line(string text) => _report.Add(text);
}
'@

$source = $source.Replace('__DLL__', $dllPath.Replace('\', '\\'))
Add-Type -Language CSharp -TypeDefinition $source | Out-Null

[NamesProbe]::Core = (Resolve-Path $coreDll).Path
$result = [NamesProbe]::Run()
Write-Host $result

foreach ($required in @(
    'PARITY_OK', 'GUARD_NUL declined=3/3', 'ascii_fold_would_mislead=0',
    'rozdilu_core_vs_produkcni_tabulka=0', 'jadro_prijal=16', 'jadro_prijal_mutaci=0',
    'GUARD astral: rovnost_s_ascii=False', 'managed_shoduje=0',
    'reparse_junction=True', 'rozdilu=0 (vlastni scratch'
)) {
    if ($result -notmatch [regex]::Escape($required)) {
        throw "Sonda neohlásila '$required' - buď padla hranice, nebo neměřila to, co má."
    }
}
if ($result -match 'SWEEP_POZOR|TABLE_POZOR|FILES_DIFF|  DIFF ') { throw 'Nález v tabulkách nebo na hranicích.' }
