$ErrorActionPreference = 'Stop'

# Dávka 101: strážná pravidla nad textem odpovídá jádro.
#
# Šest pravidel stojí před tím, než aplikace něco rozbalí, přepíše nebo
# stáhne: kontrola členů archivu a typů položek (`ArchiveSafetyService`),
# jméno služby, kterou smí transakce pozastavit (`GTweakPortCatalog`), cesta
# naplánovaného úkolu (`TaskSchedulerService`), původ installeru
# (`AppUpdateService`) a tvar commitu upstream zdroje (`WinUtilServicePolicy`).
# Portuje je zákon z dávek 93, 98 a 99: hranice, která musí být fail-closed.
#
# Jednotkou parity je jeden verdikt nad jedním textem. Nad týmiž vstupy běží
# tři implementace:
#   Oracle   = managed pravidla přesně tak, jak stála před portem - včetně
#              prelude `IsNullOrWhiteSpace` / `IsPathRooted` a včetně mezí na
#              prázdném a 20 000řádkovém výčtu, které v managed preludu
#              zůstaly, aby výjimka měla týž text;
#   Wired    = produkční `ValidateListedEntry`, `ValidateVerboseEntryTypes`,
#              `ValidateServiceStartName`, `ValidatePath`,
#              `InstallerUrlIsOfficial`, `IsCommit` - tedy cesta už
#              native-first s nedotčeným managed fallbackem;
#   Answered = `RustNativeCore.TryRead*`, která říká, zda o vstup se jádro
#              postaralo. Bez ní by sonda prošla i nad jádrem, které tam není.
#
# Jádro odpovídá jen tehdy, když je verdikt jednoznačný, a sekce GUARD měří,
# na čem ta jednoznačnost stojí: facade nepustí text s vnitřní nulou,
# `entry_guard` mlčí nad jednotkami mimo ASCII a mimo tři superskripty, a to
# proto, že `StringComparer.OrdinalIgnoreCase` se po celém BMP nesrovná s žádným
# ASCII znakem - což sonda ověřuje sweepingem, nikoli příkladem.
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

# Read-only sonda: nemeni system, jen vola cista pravidla nad textem.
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

public static class GuardsProbe
{
    public static string Core;

    private const string Prefix =
        "https://github.com/Spankycze/Glass-Optimizer/releases/download/";
    private const string Dll = "__DLL__";
    private const int ToolLimit = 1048575;

    private static readonly char Sep = Path.DirectorySeparatorChar;
    private static readonly string[] LineSeparators = { "\r\n", "\n", "\r" };

    private static MethodInfo _entry, _listing, _service, _task, _url, _commit;
    private static MethodInfo _tryEntry, _tryListing, _tryService, _tryTask, _tryUrl, _tryCommit;

    private static int _differences, _answers, _declines, _accepted, _refused;
    private static readonly List<string> _report = new List<string>();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, EntryPoint = "spanky_archive_entry_parts_are_safe", CallingConvention = CallingConvention.Cdecl)]
    private static extern int EntryPtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_service_start_name_is_valid", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ServicePtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_git_commit_is_canonical", CallingConvention = CallingConvention.Cdecl)]
    private static extern int CommitPtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_archive_entry_parts_are_safe", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int EntryExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_archive_listing_types_are_plain", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ListingExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_service_start_name_is_valid", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ServiceExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_task_path_is_valid", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int TaskExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_release_installer_url_is_official", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int UrlExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_git_commit_is_canonical", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int CommitExport(string text);

    private static int CoreDirect(string label, string text) => label switch
    {
        "ENTRY" => EntryExport(text),
        "LISTING" => ListingExport(text),
        "SERVICE" => ServiceExport(text),
        "TASKPATH" => TaskExport(text),
        "URL" => UrlExport(text),
        _ => CommitExport(text),
    };

    public static string Run()
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        var core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type archive = core.GetType("SpankyhoOptimizer.Services.ArchiveSafetyService", true);
        Type ports = core.GetType("SpankyhoOptimizer.Services.GTweakPortCatalog", true);
        Type scheduler = core.GetType("SpankyhoOptimizer.Services.TaskSchedulerService", true);
        Type update = core.GetType("SpankyhoOptimizer.Services.AppUpdateService", true);
        Type policy = core.GetType("SpankyhoOptimizer.Services.WinUtilServicePolicy", true);
        Type facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);

        _entry = archive.GetMethod("ValidateListedEntry", All);
        _listing = archive.GetMethod("ValidateVerboseEntryTypes", All);
        _service = ports.GetMethod("ValidateServiceStartName", All);
        _task = scheduler.GetMethod("ValidatePath", All);
        _url = update.GetMethod("InstallerUrlIsOfficial", All);
        _commit = policy.GetMethod("IsCommit", All);
        _tryEntry = facade.GetMethod("TryReadArchiveEntryPartsAreSafe", All);
        _tryListing = facade.GetMethod("TryReadArchiveListingIsPlain", All);
        _tryService = facade.GetMethod("TryReadServiceStartNameIsValid", All);
        _tryTask = facade.GetMethod("TryReadTaskPathIsValid", All);
        _tryUrl = facade.GetMethod("TryReadInstallerUrlIsOfficial", All);
        _tryCommit = facade.GetMethod("TryReadGitCommitIsCanonical", All);
        Line("WIRED ValidateListedEntry / ValidateVerboseEntryTypes / ValidateServiceStartName / ValidatePath / InstallerUrlIsOfficial / IsCommit");

        Classify("ENTRY", EntryCorpus(),
            delegate (string t) { return !Throws(_entry, t); }, EntryOracle, _tryEntry);
        Classify("LISTING", ListingCorpus(),
            delegate (string t) { return !Throws(_listing, t); }, ListingOracle, _tryListing);
        Classify("SERVICE", ServiceCorpus(),
            delegate (string t) { return !Throws(_service, t); }, ServiceOracle, _tryService);
        Classify("TASKPATH", TaskCorpus(),
            delegate (string t) { return !Throws(_task, t); }, TaskOracle, _tryTask);
        Classify("URL", UrlCorpus(),
            delegate (string t) { return (bool)_url.Invoke(null, new object[] { t }); }, UrlOracle, _tryUrl);
        Classify("COMMIT", CommitCorpus(),
            delegate (string t) { return (bool)_commit.Invoke(null, new object[] { t }); }, CommitOracle, _tryCommit);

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

    private static void Classify(string label, List<string> corpus, Func<string, bool> wired,
        Func<string, bool> oracle, MethodInfo tryRead)
    {
        int diffs = 0, acc = 0, rej = 0, ans = 0, dec = 0;
        foreach (string text in corpus)
        {
            bool w = wired(text), o = oracle(text);
            bool a = Answered(tryRead, text);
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

    private static bool Throws(MethodInfo voidRule, string text)
    {
        try { voidRule.Invoke(null, new object[] { text }); return false; }
        catch (TargetInvocationException e) when (e.InnerException is ArgumentException ||
                                                  e.InnerException is InvalidDataException) { return true; }
    }

    // ---------- korpusy ----------

    private static List<string> EntryCorpus()
    {
        string[] names =
        {
            "a", "setup.exe", "sub\\config.ini", ".", "..", "x.", "x ", " x", "x:y", "x|y",
            "a<b>c\"d?.txt", "a\tb", "a\u0001b", "*", "?", "con", "CON", "CoN.txt", "nul",
            "NUL.dat", "PRN", "aux", "AUX", "CONIN$", "CONOUT$", "COM1", "com9", "LPT3",
            "lpt1", "COM\u00B9", "LPT\u00B2", "COM\u00B3", "COM.sys", "COM10", "COMA",
            "CoN\u0131N$", "\u00FCn\u00EFcode.exe", "K\u212A.exe", "x\u00E9<y", "x\u00B9y",
            "drivers\\..", "..\\drivers", "C:relative", "C:\\absolute", "\\absolute",
            "/", "\\", "   ", "a/../b", "a/./b", "nul.txt"
        };
        string[] prefixes = { "", ".\\", "./", "drivers\\", "..\\", "drivers\\..\\" };
        var list = new List<string>();
        foreach (string prefix in prefixes)
            foreach (string name in names)
                list.Add(prefix + name);
        // Stejne radky, ktere provadi i produkni smoke test.
        foreach (string entry in new[]
        {
            "drivers\\setup.exe", "drivers\\sub\\config.ini", ".",
            "..", "drivers\\..\\escape.exe", "drivers/..", "drivers\\trailing. ",
            "drivers\\trailing.", "drivers\\payload:stream", "drivers\\pipe|name",
            "drivers\\a<b>c\"d?.txt", "drivers\\tab\tname", "drivers\\a\u0001control",
            "CON", "con", "CoN.txt", "system\\CONOUT$.txt", "PRN.dat",
            "drivers\\COM1.sys", "drivers\\com9.dll", "drivers\\LPT3.txt",
            "drivers\\COM\u00B9.sys", "drivers\\LPT\u00B2.dll", "C:relative\\setup.exe",
            "/absolute/setup.exe", "drivers\\ünïcode.exe", "drivers\\CoN\u0131N$",
            "a\u0000b", "\\a\u0000b", "NUL"
        })
            list.Add(entry);
        list.Add(string.Empty);
        list.Add(new string('a', ToolLimit));
        list.Add(new string('a', ToolLimit + 1));
        return list;
    }

    private static List<string> ListingCorpus()
    {
        var list = new List<string>
        {
            "",
            "\n\n",
            "-rw-r--r-- 0 0 12 Jan 1 00:00 drivers/setup.exe\ndrwxr-xr-x 0 0 0 Jan 1 00:00 drivers/\n",
            "-rw-r--r-- 0 0 12 Jan 1 00:00 a\r\n-rw-r--r-- 0 0 1 Jan 1 00:00 b",
            "lrwxrwxrwx 0 0 2 Jan 1 00:00 link\n",
            "hrw-r--r-- 0 0 2 Jan 1 00:00 hard\n",
            "crw-r--r-- 0 0 2 Jan 1 00:00 char\n",
            "brw-r--r-- 0 0 2 Jan 1 00:00 block\n",
            "srw-r--r-- 0 0 2 Jan 1 00:00 fifo\n",
            "-rw-r--r-- 0 0 1 Jan 1 00:00 a\nlrwxrwxrwx 0 0 2 Jan 1 00:00 b\n-rw-r--r-- 0 0 3 Jan 1 00:00 c",
            "\r-rw-r--r-- 0 0 1 Jan 1 00:00 a",
            "drwxr-xr-x 0 0 0 Jan 1 00:00 dir/",
            "a\u0000-rw 0 0 0 x",
            "lrwxrwxrwx 0 0 1 Jan 1 00:00 \u00E1"
        };
        var many = new StringBuilder();
        for (int i = 0; i < 20_001; i++) many.Append("-rw-r--r-- 0 0 1 Jan 1 00:00 f").Append(i).Append('\n');
        list.Add(many.ToString());
        return list;
    }

    private static List<string> ServiceCorpus()
    {
        var list = new List<string>();
        foreach (string name in new[]
        {
            "Spooler", "sPooLeR", "WSearch", "BITS", "a", "A", "0", "_x", "-x", "x-y_z9",
            "", " ", "   ", "\t", "a b", "a:b", "a\\b", "a/b", "a.b", "\u00DCslu\u017Eba",
            "x\u212A", "K\u212A", new string('a', 80), new string('a', 81), "a\u0000b",
            "DIS\u00B2K", "COM1", "\u0131", "\u017F"
        })
            list.Add(name);
        return list;
    }

    private static List<string> TaskCorpus()
    {
        var list = new List<string>();
        foreach (string path in new[]
        {
            "\\", "\\Microsoft", "\\Microsoft\\Windows\\AppModel", "\\a\\b", "\\a\\",
            "\\\\a", "\\a\\\\b", "\\a\\.\\b", "\\a\\..\\b", "\\a\\b\\.", "\\a\rb", "\\a\nb",
            "\\a\u0000b", "\\ ", "\\x\u00FD\\y", "\\NUL", "\\..", "\\.", "\\a\\b\\c\\..\\d",
            "a\\b", "", "   ", "\\Spooler\u0131", "\\K\u212A"
        })
            list.Add(path);
        list.Add("\\" + new string('a', ToolLimit));
        return list;
    }

    private static List<string> UrlCorpus()
    {
        var list = new List<string>();
        foreach (string url in new[]
        {
            Prefix + "17.103.0/Glass_Optimizer_Setup_Compact.exe",
            Prefix.ToUpperInvariant() + "X/A.EXE",
            Prefix,
            "",
            "http://github.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe",
            Prefix.TrimEnd('/'),
            "https://github.com/Spankycze/Glass-Optimizer/releases/downloadX/a.exe",
            "https://github.com/someone-else/Glass-Optimizer/releases/download/1/a.exe",
            "https://evil.example/?u=" + Prefix,
            "https://github.com/Spankycze\\Glass-Optimizer/releases/download/1/a.exe",
            "https://github.com/Spanky\u0131cze/Glass-Optimizer/releases/download/1/a.exe",
            "https://g\u00E9ithub.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe",
            "\u017Fttps://github.com/Spankycze/Glass-Optimizer/releases/download/1/a.exe",
            Prefix + "17/V\u00FDborn\u00FD.exe",
            "a\u0000" + Prefix,
            "   " + Prefix,
            Prefix.Replace("S", "\u017F"),
            Prefix.ToLowerInvariant() + "1/a.exe"
        })
            list.Add(url);
        return list;
    }

    private static List<string> CommitCorpus()
    {
        return new List<string>
        {
            "0123456789abcdef0123456789abcdef01234567",
            "ABCDEF0123456789ABCDEF0123456789ABCDEF01",
            "",
            "0123456789abcdef0123456789abcdef0123456",
            "0123456789abcdef0123456789abcdef012345678",
            "0123456789abcdefg123456789abcdef01234567",
            "0123456789abcdef 123456789abcdef01234567",
            "0123456789abcdef-123456789abcdef01234567",
            "\u017E123456789abcdef0123456789abcdef01234567",
            "0123456789abcdef0123456789abcdef01234567\n",
            "0123456789abcdef0123456789abcdef01234567\u0000",
            "\u0661\u0662\u0663456789abcdef0123456789abcdef01234567",
            null
        };
    }

    // ---------- oracle: pravidla pred portem, doslova ----------

    private static bool EntryOracle(string raw)
    {
        string entry = raw.Replace('/', Sep);
        if (string.IsNullOrWhiteSpace(entry) || Path.IsPathRooted(entry)) return false;
        string[] parts = entry.Split(Sep, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (i == 0 && part == ".") continue;
            if (part == ".." || part == "." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => c < 32 || c is ':' or '<' or '>' or '"' or '|' or '?' or '*'))
                return false;
            string device = part.Split('.')[0];
            if (device.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                (device.Length == 4 &&
                 ((device.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                   device.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                  device[3] is (>= '1' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3')))
                return false;
        }
        return true;
    }

    private static bool ListingOracle(string listing)
    {
        string[] lines = listing.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines.Length > 20000) return false;
        foreach (string line in lines)
            if (line.Length == 0 || line[0] is not ('-' or 'd')) return false;
        return true;
    }

    private static bool ServiceOracle(string service) =>
        !(string.IsNullOrWhiteSpace(service) || service.Length > 80 ||
            !service.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-'));

    private static bool TaskOracle(string path) =>
        !(string.IsNullOrWhiteSpace(path) || !path.StartsWith('\\') ||
            path.EndsWith('\\') || path.Contains("\\\\", StringComparison.Ordinal) ||
            path.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0 ||
            path.Split('\\', StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment == "." || segment == ".."));

    private static bool UrlOracle(string url) =>
        url.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    private static bool CommitOracle(string commit) =>
        commit != null && commit.Length == 40 && commit.All(Uri.IsHexDigit);

    // ---------- GUARD: hranice, o nichz dokumentace tvrdi, ze platí ----------

    private static void Guards()
    {
        Line("GUARD null pointer (syrové exporty): entry=" + EntryPtr(IntPtr.Zero) +
            " service=" + ServicePtr(IntPtr.Zero) + " commit=" + CommitPtr(IntPtr.Zero) +
            " (ocekava se -1, zadny verdikt)");

        // Text s vnitrni nulou facade odepre; verdikt musi zustat managed a stejny.
        var nulCases = new Dictionary<MethodInfo, string>
        {
            { _tryEntry, "a\u0000b" },
            { _tryListing, "a\u0000-rw 0 0 0 x" },
            { _tryService, "Spooler\u0000" },
            { _tryTask, "\\a\u0000b" },
            { _tryUrl, "a\u0000" + Prefix },
            { _tryCommit, "0123456789abcdef0123456789abcdef01234567\u0000" }
        };
        int declined = 0;
        foreach (KeyValuePair<MethodInfo, string> pair in nulCases)
            if (!Answered(pair.Key, pair.Value)) declined++;
        Line("GUARD vnitrni nula: pravidel=" + nulCases.Count + " odmítnuto=" + declined +
            " (vsechna musi odpovedet managed, ne jadro)");

        // Cetni strop: na hrani ci jadro odpovi, za hrani ne; verdikt je tak ci tak stejny.
        bool atLimit = Answered(_tryEntry, new string('a', ToolLimit));
        bool overLimit = Answered(_tryEntry, new string('a', ToolLimit + 1));
        Line("GUARD strop " + ToolLimit + ": na_hrane_odpovedel=" + atLimit +
            " za_stropem_odmitl=" + !overLimit +
            " verdikt_na_hrane=" + (!Throws(_entry, new string('a', ToolLimit))) +
            " verdikt_za_hranou=" + (!Throws(_entry, new string('a', ToolLimit + 1))));

        // Tvrzeni obou modulu: OrdinalIgnoreCase neslozi zadnou jednotku >= U+0080
        // na zadny ASCII znak. Meri se pres cely BMP, nikoli na prikladech.
        var needles = new List<string>();
        for (int c = 0x20; c < 0x7F; c++) needles.Add(((char)c).ToString());
        var comparer = StringComparer.OrdinalIgnoreCase;
        int misleads = 0, checkedUnits = 0;
        for (int cp = 0x80; cp <= 0xFFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF) continue;
            checkedUnits++;
            string probe = ((char)cp).ToString();
            foreach (string needle in needles)
                if (comparer.Equals(probe, needle)) { misleads++; break; }
        }
        Line("GUARD BMP sweep: jednotek=" + checkedUnits +
            " ascii_fold_would_mislead=" + misleads +
            " (0 => jadro muze nad U+0080 odpovedet false bez tabulky)");

        // Mimo BMP rozhoduje delka: dvounitovy surrogatovy par nema delku jehly.
        bool astral = comparer.Equals(char.ConvertFromUtf32(0x10400), "A");
        bool astralPrefix = ("A" + char.ConvertFromUtf32(0x10400) + "BC")
            .StartsWith("ABC", StringComparison.OrdinalIgnoreCase);
        Line("GUARD astral: rovnost=" + astral + " prefix=" + astralPrefix);
    }

    private static void Timings()
    {
        // Poctive: tohle je pokryti, ne zrychleni - FFI preprava textu se meri.
        TimeRule("ENTRY", EntryCorpus(), EntryOracle, t => !Throws(_entry, t), 20);
        TimeRule("LISTING", ListingCorpus(), ListingOracle, t => !Throws(_listing, t), 40);
        TimeRule("SERVICE", ServiceCorpus(), ServiceOracle, t => !Throws(_service, t), 200);
        TimeRule("TASKPATH", TaskCorpus(), TaskOracle, t => !Throws(_task, t), 200);
        TimeRule("URL", UrlCorpus(), UrlOracle, t => (bool)_url.Invoke(null, new object[] { t }), 200);
        TimeRule("COMMIT", CommitCorpus(), CommitOracle, t => (bool)_commit.Invoke(null, new object[] { t }), 200);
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
        if (text.Length > 24) return "\"" + text[..24] + "...\" (delka " + text.Length + ")";
        return "\"" + text.Replace("\r", "\\r").Replace("\n", "\\n")
                          .Replace("\0", "\\0").Replace("\"", "'") + "\"";
    }

    private static void Line(string text) => _report.Add(text);
}
'@

$source = $source.Replace('__DLL__', $dllPath.Replace('\', '\\'))
Add-Type -Language CSharp -TypeDefinition $source | Out-Null

[GuardsProbe]::Core = (Resolve-Path $coreDll).Path
$result = [GuardsProbe]::Run()
Write-Host $result
if ($result -notmatch 'PARITY_OK') { throw 'Parita strážných pravidel nesedí.' }
