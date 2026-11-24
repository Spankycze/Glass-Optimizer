$ErrorActionPreference = 'Stop'

# Davka 103: tri tabulky, nad kterymi rozhoduje prepnuti nebo zásah, odpovida jádro.
#
# Predpony cest naplánovaných úloh (`TaskSafetyService`), tier jména služby včetně
# instance jednoho uživatele (`ServiceSafetyService`) a sekce, do kterých si
# automatický ladící engine nesáhne (`AiAutomaticMutationGuard`). Portuje je zákon
# z dávek 93 a 98-102: omyl ve svolující straně zakáže servising, vypne kritickou
# službu nebo pustí engine do/manual-only teritoria, tedy hranice musi být
# fail-closed.
#
# Jednotkou parity je jedna úroveň (0 Safe, 1 Conditional, 2 Critical) nebo jeden
# verdikt nad jednim textem. Nad týmiž vstupy beži tři implementace:
#   Oracle  = managed pravidla přesně tak, jak stála před portem - oba řetězce
#             `StartsWith`, oba `HashSet(OrdinalIgnoreCase)` i `NormalizeServiceName`;
#   Wired   = produkční `Classify`, `IsProtectedManualSection`, `IsAiOwnedMutation`,
#             tedy cesta už native-first s nedotčeným managed fallbackem;
#   Answered= `RustNativeCore.TryRead*`, která říká, zda o vstup se jádro postaralo.
#
# Na rozdíl od dávek 101 a 102 tu jádro nad U+007F neodmítá - odpoví. Stoji to na
# tom, ze vsechny polozky tabulek jsou ASCII a ze managed ignore-case srovnani
# nikdy nesloži jednotku >= U+0080 na ASCII jednotku; sweep v sekci GUARD to meri
# nad jehlami vlastnich tabulek a za kazdou polozkou i substituci.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = @(
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Release\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll",
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Debug\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll"
) | Where-Object { Test-Path $_ } |
    Sort-Object { (Get-Item $_).LastWriteTimeUtc } -Descending |
    Select-Object -First 1
if (-not $coreDll) { throw 'Neexistuje SpankyhoOptimizer.Core.dll - sonda musi mírit na čerstvý Release nebo Debug.' }
if (-not (Test-Path $dllPath)) { throw "Neexistuje $dllPath" }

# Sonda nemeni system: nikam nezapisuje, jen vola C# a C funkce.
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

public static class TiersProbe
{
    public static string Core;

    private const string Dll = "__DLL__";
    private const int ToolLimit = 1048575;
    private const uint ExpectedAbi = 0x000D4000;

    // Kopie tabulek presne ve tvaru, v jakem staly v produkcnim kodu pred portem.
    private static readonly string[] TaskCritical =
    {
        "\\Microsoft\\Windows\\TaskScheduler\\", "\\Microsoft\\Windows\\Servicing\\",
        "\\Microsoft\\Windows\\WindowsUpdate\\", "\\Microsoft\\Windows\\UpdateOrchestrator\\",
        "\\Microsoft\\Windows\\WaaSMedic\\", "\\Microsoft\\Windows\\Registry\\",
        "\\Microsoft\\Windows\\RecoveryEnvironment\\"
    };
    private static readonly string[] TaskConditional =
    {
        "\\Microsoft\\Windows\\Defrag\\", "\\Microsoft\\Windows\\DiskCleanup\\",
        "\\Microsoft\\Windows\\Maintenance\\", "\\Microsoft\\Windows\\Diagnosis\\",
        "\\Microsoft\\Windows\\DiskDiagnostic\\", "\\Microsoft\\Windows Defender\\",
        "\\Microsoft\\Windows\\Windows Error Reporting\\"
    };
    private static readonly string[] ServiceCritical =
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "PlugPlay", "Power", "EventLog", "Winmgmt",
        "Dhcp", "Dnscache", "NlaSvc", "NSI", "LanmanWorkstation", "ProfSvc",
        "UserManager", "Schedule", "CryptSvc", "Appinfo", "BFE", "SamSs", "LSM",
        "BrokerInfrastructure", "CoreMessagingRegistrar", "StateRepository",
        "SystemEventsBroker", "gpsvc"
    };
    private static readonly string[] ServiceConditional =
    {
        "WSearch", "SysMain", "Spooler", "BluetoothUserService", "bthserv", "XboxGipSvc",
        "XblAuthManager", "XblGameSave", "WpnService", "WpnUserService", "WbioSrvc",
        "TabletInputService", "OneSyncSvc", "CDPUserSvc", "UserDataSvc", "UnistoreSvc",
        "cbdhsvc", "DevicesFlowUserSvc", "Audiosrv", "AudioEndpointBuilder"
    };
    private static readonly string[] ManualSections = { "system", "ui", "privacy", "defender" };
    private static readonly string[] Groups =
    {
        "", "Background", "Explorer", "File Explorer", "explorer", "Search", "Security"
    };

    private static readonly HashSet<string> CriticalSet =
        new HashSet<string>(ServiceCritical, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ConditionalSet =
        new HashSet<string>(ServiceConditional, StringComparer.OrdinalIgnoreCase);

    private static MethodInfo _taskClassify, _serviceClassify, _manual, _owned;
    private static MethodInfo _tryTask, _tryService, _tryManual, _tryOwned;
    private static Type _tweakType;
    private static PropertyInfo _id, _section, _group;

    private static int _differences, _answered, _declined, _critical, _conditional, _safe;
    private static readonly List<string> _report = new List<string>();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, EntryPoint = "spanky_task_path_safety_level", CallingConvention = CallingConvention.Cdecl)]
    private static extern int TaskPtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_service_name_safety_level", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ServicePtr(IntPtr text);

    [DllImport(Dll, EntryPoint = "spanky_task_path_safety_level", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int TaskExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_service_name_safety_level", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ServiceExport(string text);

    [DllImport(Dll, EntryPoint = "spanky_ai_tweak_section_is_manual", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int ManualExport(string section, string group);

    [DllImport(Dll, EntryPoint = "spanky_ai_tweak_id_is_owned", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int OwnedExport(string id);

    public static string Run()
    {
        uint abi = spanky_native_version();
        Line("ABI 0x" + abi.ToString("X8") + " (czekano 0x" + ExpectedAbi.ToString("X8") + ")");
        if (abi < ExpectedAbi) Line("ABI_POZOR jadro neobsahuje tabulky tieru");

        var core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type task = core.GetType("SpankyhoOptimizer.Services.TaskSafetyService", true);
        Type service = core.GetType("SpankyhoOptimizer.Services.ServiceSafetyService", true);
        Type guard = core.GetType("SpankyhoOptimizer.Services.AiAutomaticMutationGuard", true);
        Type facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        _tweakType = core.GetType("SpankyhoOptimizer.Models.TweakDefinition", true);
        _id = _tweakType.GetProperty("Id");
        _section = _tweakType.GetProperty("Section");
        _group = _tweakType.GetProperty("Group");

        _taskClassify = task.GetMethod("Classify", All);
        _serviceClassify = service.GetMethod("Classify", All);
        _manual = guard.GetMethod("IsProtectedManualSection", All);
        _owned = guard.GetMethod("IsAiOwnedMutation", All);
        _tryTask = facade.GetMethod("TryReadTaskPathSafetyLevel", All);
        _tryService = facade.GetMethod("TryReadServiceNameSafetyLevel", All);
        _tryManual = facade.GetMethod("TryReadAiTweakSectionIsManual", All);
        _tryOwned = facade.GetMethod("TryReadAiTweakIdIsOwned", All);
        Line("WIRED Classify / Classify / IsProtectedManualSection / IsAiOwnedMutation");

        TierCorpus("TASK", TaskCorpus(),
            delegate (string t) { return TaskLevel(_taskClassify.Invoke(null, new object[] { t })); },
            TaskOracle, _tryTask);

        TierCorpus("SERVICE", ServiceCorpus(),
            delegate (string t) { return ServiceLevel(_serviceClassify.Invoke(null, new object[] { t })); },
            ServiceOracle, _tryService);

        BoolCorpus("AI-SECTION", SectionPairs(),
            delegate (string s, string g)
            {
                return (bool)_manual.Invoke(null, new object[] { Tweak("ai.probe", s, g) });
            },
            ManualOracle, _tryManual);

        BoolCorpus("AI-ID", IdPairs(),
            delegate (string s, string g)
            {
                return (bool)_owned.Invoke(null, new object[] { Tweak(s, "performance", "Background") });
            },
            delegate (string s, string g) { return OwnedOracle(s); }, _tryOwned);

        TableDiff();
        Guards();
        Timings();

        Line("TIERS critical=" + _critical + " conditional=" + _conditional + " safe=" + _safe);
        Line("ANSWERS core=" + _answered + " declined=" + _declined);
        Line("TOTAL_DIFFERENCES " + _differences);
        bool meaningful = _differences == 0 && _critical > 0 && _conditional > 0 &&
            _safe > 0 && _answered > 0 && _declined > 0;
        Line(meaningful ? "PARITY_OK" : "PARITY_FAIL differences=" + _differences +
            " critical=" + _critical + " conditional=" + _conditional +
            " safe=" + _safe + " answers=" + _answered);
        return string.Join(Environment.NewLine, _report);
    }

    // ---------- produkce vs. oracle ----------

    private static int TaskLevel(object info) => Level(info);

    private static int ServiceLevel(object info) => Level(info);

    private static int Level(object info)
    {
        object level = info.GetType().GetProperty("Level").GetValue(info);
        return (int)Enum.ToObject(level.GetType(), (int)level);
    }

    private static object Tweak(string id, string section, string group)
    {
        object tweak = Activator.CreateInstance(_tweakType);
        _id.SetValue(tweak, id);
        _section.SetValue(tweak, section);
        _group.SetValue(tweak, group);
        return tweak;
    }

    private static void TierCorpus(string label, List<string> corpus, Func<string, int> wired,
        Func<string, int> oracle, MethodInfo tryRead)
    {
        int diffs = 0, ans = 0, dec = 0, crit = 0, cond = 0, safe = 0;
        foreach (string text in corpus)
        {
            int w = wired(text), o = oracle(text);
            bool a = TierAnswered(tryRead, text);
            if (a) ans++; else dec++;
            if (w == 2) crit++; else if (w == 1) cond++; else safe++;
            if (w != o)
            {
                diffs++;
                if (diffs <= 6)
                    Line("  DIFF " + label + " " + Show(text) + " produkce=" + w + " oracle=" + o +
                        " answered=" + a);
            }
            if (a && DirectTier(label, text) != w)
            {
                diffs++;
                if (diffs <= 6) Line("  DIRECT_DIFF " + label + " " + Show(text));
            }
        }
        Line(label + " corpus=" + corpus.Count + " critical=" + crit + " conditional=" + cond +
            " safe=" + safe + " answered=" + ans + " declined=" + dec + " differences=" + diffs);
        _differences += diffs; _answered += ans; _declined += dec;
        _critical += crit; _conditional += cond; _safe += safe;
    }

    private static void BoolCorpus(string label, List<string[]> pairs, Func<string, string, bool> wired,
        Func<string, string, bool> oracle, MethodInfo tryRead)
    {
        int diffs = 0, ans = 0, dec = 0, yes = 0, no = 0;
        foreach (string[] pair in pairs)
        {
            string first = pair[0];
            string second = pair.Length > 1 ? pair[1] : null;
            bool w = wired(first, second), o = oracle(first, second);
            bool a = BoolAnswered(tryRead, pair);
            if (a) ans++; else dec++;
            if (w) yes++; else no++;
            if (w != o)
            {
                diffs++;
                if (diffs <= 6)
                    Line("  DIFF " + label + " " + Show(first) + " / " + Show(second) +
                        " produkce=" + w + " oracle=" + o + " answered=" + a);
            }
            if (a && (label == "AI-SECTION"
                    ? ManualExport(first, second) != (w ? 1 : 0)
                    : OwnedExport(first) != (w ? 1 : 0)))
            {
                diffs++;
                if (diffs <= 6) Line("  DIRECT_DIFF " + label + " " + Show(first));
            }
        }
        Line(label + " pripadu=" + pairs.Count + " chráneny=" + yes + " volny=" + no +
            " answered=" + ans + " declined=" + dec + " differences=" + diffs);
        _differences += diffs; _answered += ans; _declined += dec;
        if (yes == 0 || no == 0) Line("CORPUS_POZOR " + label + " je jednostranny");
    }

    private static bool TierAnswered(MethodInfo tryRead, string text)
    {
        object[] args = { text, -1 };
        return (bool)tryRead.Invoke(null, args);
    }

    private static bool BoolAnswered(MethodInfo tryRead, string[] pair)
    {
        object[] args = pair.Length == 2 ? new object[] { pair[0], pair[1], false }
                                         : new object[] { pair[0], false };
        return (bool)tryRead.Invoke(null, args);
    }

    private static int DirectTier(string label, string text) =>
        label == "TASK" ? TaskExport(text) : ServiceExport(text);

    // ---------- korpusy ----------

    private static List<string> TaskCorpus()
    {
        var list = new List<string>();
        foreach (string prefix in TaskCritical.Concat(TaskConditional))
        {
            foreach (string variant in Spellings(prefix))
            {
                list.Add(variant);
                list.Add(variant + "X");
                list.Add(variant + "Sub\\Leaf");
            }
        }
        list.AddRange(new[]
        {
            null, "", " ", "\\Microsoft", "\\Microsoft\\", "\\Microsoft\\Windows\\",
            "\\Microsoft\\Windows\\TaskScheduler", "\\Microsoft\\Windows\\Task_schedular\\X",
            "\\Microsoft\\Windows\\ServicingX\\X", "\\Microsoft\\Windows\\Defrag",
            "\\Microsoft\\Windows\\Defrags\\X", "\\Microsoft\\Windows Defender",
            "\\Microsoft\\Windows\\Windows Error Reporting", "\\Microsoft\\Windows\\Registry",
            "\\Microsoft\\Windows\\WaaSMedic", "\\TaskScheduler\\X",
            "\\Foo\\Microsoft\\Windows\\Servicing\\X", "\\Microsoft\\windows\\waaSMedic\\",
            "\\Microsoft\\Windows\\Defrag\\ScheduledDefrag",
            "\\Microsoft\\Windows\\UpdateOrchestrator\\Reboot_WorkStation",
            "\\Microsoft\\Windows\\Registry\\Registry",
            "\\Microsoft\\Windows\\Maintenance\\DiskDiagnostic\\X",
            "\\GoogleUpdate\\Task", "\\Mozilla\\Firefox Software Update",
            "\\Razer\\RazerCentralLaunch", "\\Optimize\\Nasiadka \\Dlaha",
            "\\Microsoft\\Windows\\Taskſcheduler\\X", "\\microsoft\\windows\\defraſ\\X",
            "\\Microsoft\\Windows\\Regıstry\\X", "\\Microsoft\\Windows\\WaaSMedic\u0000\\X",
            "\\Microsoft\\Windows\\Registry" + "\U0001D42B" + "\\X",
            new string('a', ToolLimit), "\\Microsoft\\Windows\\Servicing\\" + new string('x', ToolLimit)
        });
        return list;
    }

    private static List<string> ServiceCorpus()
    {
        var list = new List<string>();
        foreach (string name in ServiceCritical.Concat(ServiceConditional))
            list.AddRange(Spellings(name));
        list.AddRange(new[]
        {
            null, "", " ", "\t", "NotAService", "WSearchr", "Power Scheme",
            "MyPowerService", "XSearch", "ScheduleX", "schedule", "GPSVC",
            "CDPUserSvc_a1b2", "CDPUserSvc_123", "CDPUserSvc_12345678",
            "CDPUserSvc_123456789", "CDPUserSvc_123g", "_1234", "WSearch_", "_WSearch",
            "WpnUserService_1F2E3D", "cbdhsvc_ABCD", "StateRepository_00ff",
            "BluetoothUserService_deadbeef", "DevicesFlowUserSvc_bead",
            "UserDataSvc_cafe", "UnistoreSvc_BEEF", "TabletInputService_ffff0000",
            "WSearch_12 34", "W\u017Fearch", "Power\u0131", "Sрooler", "bthſerv",
            "Power\U0001D42B", "Audiosrv\u0000", "WSearch" + new string('a', ToolLimit),
            new string('a', ToolLimit + 1)
        });
        return list;
    }

    private static List<string[]> SectionPairs()
    {
        var list = new List<string[]>();
        foreach (string section in ManualSections.Concat(new[]
            { "performance", "network", "", "systemx", "syst", "defend", "SYSTEM", "Ui" }))
            foreach (string group in Groups)
                list.Add(new[] { section, group });
        list.Add(new[] { "performance", "ExplorerX" });
        list.Add(new[] { "performance", "Explore" });
        list.Add(new[] { "performance", "Expor" });
        list.Add(new[] { "performance", "Explore-r" });
        list.Add(new[] { "defend_er", "Background" });
        list.Add(new[] { "syſtem", "Background" });
        list.Add(new[] { "syste\u0160", "Background" });
        list.Add(new[] { "performance", "Expl\u0160orer" });
        list.Add(new[] { "performance", "ı" });
        list.Add(new[] { "privacy", "EXPLORER" });
        return list;
    }

    private static List<string[]> IdPairs()
    {
        var list = new List<string[]>();
        foreach (string id in new[]
        {
            "ai.perf.synthetic", "AI.", "Ai_x", "ai", "a.", "sys.inventory",
            "privacy.websearch", "", " ai.startup", "ai", "performance", "ui.thumbcache",
            "aı.x", "áI.x", "ai.\U0001D42B"
        })
            list.Add(new[] { id });
        return list;
    }

    private static IEnumerable<string> Spellings(string name)
    {
        yield return name;
        yield return name.ToUpperInvariant();
        yield return name.ToLowerInvariant();
    }

    // ---------- oracles: presne podoby pravidel pred portem ----------

    private static int TaskOracle(string path)
    {
        string p = path ?? string.Empty;
        if (p.StartsWith("\\Microsoft\\Windows\\TaskScheduler\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Servicing\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\WindowsUpdate\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\UpdateOrchestrator\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\WaaSMedic\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Registry\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\RecoveryEnvironment\\", StringComparison.OrdinalIgnoreCase))
            return 2;

        if (p.StartsWith("\\Microsoft\\Windows\\Defrag\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\DiskCleanup\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Maintenance\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Diagnosis\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\DiskDiagnostic\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows Defender\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Windows Error Reporting\\", StringComparison.OrdinalIgnoreCase))
            return 1;

        return 0;
    }

    private static int ServiceOracle(string name)
    {
        string normalized = NormalizeOracle(name);
        if (CriticalSet.Contains(normalized)) return 2;
        if (ConditionalSet.Contains(normalized)) return 1;
        return 0;
    }

    private static string NormalizeOracle(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        int split = name.LastIndexOf('_');
        if (split > 0 && split + 1 < name.Length)
        {
            string suffix = name.Substring(split + 1);
            if (suffix.Length >= 4 && suffix.Length <= 8 && suffix.All(Uri.IsHexDigit))
                return name.Substring(0, split);
        }
        return name;
    }

    private static bool ManualOracle(string section, string group) =>
        section.Equals("system", StringComparison.OrdinalIgnoreCase) ||
        section.Equals("ui", StringComparison.OrdinalIgnoreCase) ||
        section.Equals("privacy", StringComparison.OrdinalIgnoreCase) ||
        section.Equals("defender", StringComparison.OrdinalIgnoreCase) ||
        group.Contains("Explorer", StringComparison.OrdinalIgnoreCase);

    private static bool OwnedOracle(string id) =>
        id.StartsWith("ai.", StringComparison.OrdinalIgnoreCase);

    // ---------- TABLE: diffuje samotne tabulky, ne jen korpus ----------

    private static void TableDiff()
    {
        int entries = 0, entriesAnswered = 0, mutations = 0, mutationsGraded = 0, diffs = 0;

        foreach (string prefix in TaskCritical.Concat(TaskConditional))
        {
            int wanted = TaskCritical.Contains(prefix) ? 2 : 1;
            entries++;
            if (TaskExport(prefix) == wanted) entriesAnswered++;
            foreach (string candidate in Substitutions(prefix))
            {
                if (TaskOracle(candidate) == wanted) continue;
                int core = TaskExport(candidate);
                mutations++;
                if (core == wanted) mutationsGraded++;
                if (core != TaskOracle(candidate))
                {
                    diffs++;
                    if (diffs <= 8) Line("  TABLE_DIFF TASK " + Show(candidate) + " core=" + core);
                }
            }
        }

        foreach (string name in ServiceCritical.Concat(ServiceConditional))
        {
            int wanted = CriticalSet.Contains(name) ? 2 : 1;
            entries++;
            if (ServiceExport(name) == wanted) entriesAnswered++;
            foreach (string candidate in Substitutions(name))
            {
                if (ServiceOracle(candidate) == wanted) continue;
                int core = ServiceExport(candidate);
                mutations++;
                if (core == wanted) mutationsGraded++;
                if (core != ServiceOracle(candidate))
                {
                    diffs++;
                    if (diffs <= 8) Line("  TABLE_DIFF SERVICE " + Show(candidate) + " core=" + core);
                }
            }
        }

        foreach (string section in ManualSections)
        {
            entries++;
            if (ManualExport(section, "Background") == 1) entriesAnswered++;
            foreach (string candidate in Substitutions(section))
            {
                if (ManualOracle(candidate, "Background")) continue;
                mutations++;
                if (ManualExport(candidate, "Background") == 1) mutationsGraded++;
                if (ManualExport(candidate, "Background") != (ManualOracle(candidate, "Background") ? 1 : 0))
                {
                    diffs++;
                    if (diffs <= 8) Line("  TABLE_DIFF SECTION " + Show(candidate));
                }
            }
        }

        entries++;
        if (ManualExport("performance", "Explorer") == 1) entriesAnswered++;
        entries++;
        if (OwnedExport("ai.") == 1) entriesAnswered++;

        Line("TABLE polozek=" + entries + " jadro_prijal=" + entriesAnswered +
            " mutaci=" + mutations + " jadro_prijal_mutaci=" + mutationsGraded +
            " rozdilu_core_vs_produkcni_tabulka=" + diffs);
        _differences += diffs;
        if (entriesAnswered != entries || mutationsGraded != 0)
            Line("TABLE_POZOR jadro odpovedel jinak nez produkni tabela");
        _answered += entriesAnswered;
    }

    /// Kazda polozka s jednym ASCII znakem vymeneneim za jednotku, ktera se
    /// prekladem shoduje (long s, teckovane i, harpak s hackou) - presne ta
    /// mista, kde by jadro muselo/mylit.
    private static IEnumerable<string> Substitutions(string entry)
    {
        var result = new List<string>();
        for (int i = 0; i < entry.Length; i++)
        {
            char here = entry[i];
            if (here == ' ' || here == '\\' || here == '_' || here == '.') continue;
            result.Add(entry.Substring(0, i) + "\u017F" + entry.Substring(i + 1));
            result.Add(entry.Substring(0, i) + "\u0131" + entry.Substring(i + 1));
            result.Add(entry.Substring(0, i) + "\u0160" + entry.Substring(i + 1));
            result.Add(entry.Substring(0, i) + "\U0001D42B" + entry.Substring(i + 1));
        }
        return result;
    }

    // ---------- GUARD: hranice, o nichz dokumentace tvrdi, ze plati ----------

    private static void Guards()
    {
        Line("GUARD null pointer (syrove exporty): task=" + TaskPtr(IntPtr.Zero) +
            " service=" + ServicePtr(IntPtr.Zero) + " (ocekava se -1, zadny verdikt)");

        var nulCases = new Dictionary<string, string[]>
        {
            { "task", new[] { "\\Microsoft\\Windows\\Registry\u0000\\X", null } },
            { "service", new[] { "Audiosrv\u0000", null } },
            { "section", new[] { "syst\u0000em", "Background" } },
            { "owned", new[] { "ai.\u0000", null } }
        };
        int nulDeclined = 0, nulSame = 0;
        foreach (var pair in nulCases)
        {
            string first = pair.Value[0], second = pair.Value[1];
            MethodInfo tryRead = pair.Key == "task" ? _tryTask : pair.Key == "service" ? _tryService
                : pair.Key == "section" ? _tryManual : _tryOwned;
            bool answered = pair.Key == "section"
                ? BoolAnswered(tryRead, new[] { first, second })
                : pair.Key == "owned"
                    ? BoolAnswered(tryRead, new[] { first })
                    : TierAnswered(tryRead, first);
            if (!answered) nulDeclined++;
            bool production = pair.Key == "task"
                ? TaskLevel(_taskClassify.Invoke(null, new object[] { first })) == TaskOracle(first)
                : pair.Key == "service"
                    ? ServiceLevel(_serviceClassify.Invoke(null, new object[] { first })) == ServiceOracle(first)
                    : pair.Key == "section"
                        ? (bool)_manual.Invoke(null, new object[] { Tweak("ai.probe", first, second) }) ==
                          ManualOracle(first, second)
                        : (bool)_owned.Invoke(null, new object[] { Tweak(first, "performance", "Background") }) ==
                          OwnedOracle(first);
            if (production) nulSame++;
        }
        Line("GUARD vnitrni nula: odmitnuto facade=" + nulDeclined + "/4, produkce zustala stejna=" + nulSame + "/4");
        if (nulDeclined != 4 || nulSame != 4) Line("GUARD_POZOR nula nepresla hrani");

        // Cetni strop: presne na hranici jadro odpovi, za ni uz ne, a produkce
        // se v obou pripadech shodne s oracle.
        string ceilPrefix = "\\Microsoft\\Windows\\Registry\\";
        int atCeiling = TaskExport(ceilPrefix + new string('a', ToolLimit - ceilPrefix.Length));
        int overCeiling = TaskExport(ceilPrefix + new string('a', ToolLimit - ceilPrefix.Length + 1));
        int productionAt = TaskLevel(_taskClassify.Invoke(null,
            new object[] { ceilPrefix + new string('a', ToolLimit - ceilPrefix.Length) }));
        int productionOver = TaskLevel(_taskClassify.Invoke(null,
            new object[] { ceilPrefix + new string('a', ToolLimit - ceilPrefix.Length + 1) }));
        Line("GUARD strop: na hrane=" + atCeiling + " za hrani=" + overCeiling +
            " produkce=" + productionAt + "/" + productionOver +
            " (na hrane odpoved, za ni -1 a produkci kriticka tak tak)");
        if (atCeiling != 2 || overCeiling != -1 || productionAt != 2 || productionOver != 2)
            Line("GUARD_POZOR strop plati jinak");

        // Brana: zadna jednotka >= U+0080 se nesrovnava s zadnou ASCII jednotkou
        // techto tabulek - to je to, na cem stoji, ze jadro odpovida misto toho,
        // aby odmitalo.
        var needles = new HashSet<char>();
        foreach (string entry in TaskCritical.Concat(TaskConditional)
                     .Concat(ServiceCritical).Concat(ServiceConditional)
                     .Concat(ManualSections).Concat(new[] { "Explorer", "ai." }))
            foreach (char c in entry)
                if (c < 0x0080) needles.Add(char.ToUpperInvariant(c));
        int mislead = 0, compared = 0;
        var foldable = new List<string>();
        var ascii = needles.OrderBy(c => c).ToArray();
        for (int unit = 0; unit <= 0xFFFF; unit++)
        {
            char here = (char)unit;
            if (here < 0x0080) continue;
            compared++;
            foreach (char needle in ascii)
            {
                if (char.ToString(here).Equals(char.ToString(needle), StringComparison.OrdinalIgnoreCase))
                {
                    mislead++;
                    if (mislead <= 4) Line("  POZOR " + ((int)here).ToString("X4") + " = " + needle);
                }
            }
            string asText = char.ToString(here).ToUpperInvariant();
            if (asText.Length == 1 && asText[0] < 0x0080 && asText[0] != here)
                foldable.Add(((int)here).ToString("X4") + "->" + asText);
        }
        Line("GUARD sweep jednotek=" + compared + " proti " + ascii.Length +
            " jehlami tabulek: ascii_fold_would_mislead=" + mislead +
            " priklady_kde_se_preklad_shoduje_s_ascii=" + foldable.Count +
            " [" + string.Join(" ", foldable.ToArray()) + "]");
        if (mislead != 0) Line("GUARD_POZOR brana nestoji, jadro musi nad U+007F odpoved odmitnout");
        if (foldable.Count == 0) Line("GUARD_POZOR sweep nema zadny priklad kde by se fold shodoval");

        // Samotny surrogate mimo BMP: delka se nerovna, zadna slozka to nesrovná.
        string lone = "\U0001D42B";
        Line("GUARD astral: delka_" + lone.Length + " managed_shoduje=" +
            (lone.Equals("i", StringComparison.OrdinalIgnoreCase) ? 1 : 0));
    }

    // ---------- Cas (31-52 vstupu x 200, pro srovnani tri implementaci) ----------

    private static void Timings()
    {
        var inputs = TaskCritical.Take(7).Concat(ServiceCritical.Take(13)).ToList();
        var managed = new Stopwatch();
        var wiredRun = new Stopwatch();
        var direct = new Stopwatch();
        for (int repeat = 0; repeat < 200; repeat++)
        {
            foreach (string text in inputs)
            {
                managed.Start();
                int ignored = text.StartsWith("\\") ? TaskOracle(text) : ServiceOracle(text);
                managed.Stop();
                direct.Start();
                int alsoIgnored = text.StartsWith("\\") ? TaskExport(text) : ServiceExport(text);
                direct.Stop();
                wiredRun.Start();
                int again = text.StartsWith("\\")
                    ? TaskLevel(_taskClassify.Invoke(null, new object[] { text }))
                    : ServiceLevel(_serviceClassify.Invoke(null, new object[] { text }));
                wiredRun.Stop();
                if (ignored != alsoIgnored || ignored != again)
                    Line("  TIMING_DIFF " + Show(text));
            }
        }
        int count = inputs.Count * 200;
        Line("TIMING vstupu=" + inputs.Count + " opakovani=200 celkem=" + count +
            " managed_ms=" + managed.Elapsed.TotalMilliseconds.ToString("0.00") +
            " jadro_pri_mo_ms=" + direct.Elapsed.TotalMilliseconds.ToString("0.00") +
            " produkce_reflexi_ms=" + wiredRun.Elapsed.TotalMilliseconds.ToString("0.00") +
            " (na dotaz: managed_us=" + (managed.Elapsed.TotalMicroseconds / count).ToString("0.00") +
            " jadro_us=" + (direct.Elapsed.TotalMicroseconds / count).ToString("0.00") + ")");
    }

    private static string Show(string text)
    {
        if (text == null) return "null";
        string preview = text.Length <= 44 ? text : text.Substring(0, 20) + "..." + text.Substring(text.Length - 20);
        return "\"" + preview.Replace("\0", "\\0") + "\" (" + text.Length + ")";
    }

    private static void Line(string text) => _report.Add(text);
}
'@

$compiled = $source.Replace('__DLL__', $dllPath.Replace('\', '\\'))
Add-Type -TypeDefinition $compiled -Language CSharp -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null
[TiersProbe]::Core = $coreDll

$output = [TiersProbe]::Run()
Write-Output $output

$markers = @(
    'PARITY_OK',
    'TOTAL_DIFFERENCES 0',
    'rozdilu_core_vs_produkcni_tabulka=0',
    'jadro_prijal_mutaci=0',
    'ascii_fold_would_mislead=0',
    'odmitnuto facade=4/4',
    'produkce zustala stejna=4/4',
    'TABLE polozek=65 jadro_prijal=65',
    'na hrane odpoved',
    'managed_shoduje=0',
    'WIRED Classify'
)
foreach ($marker in $markers) {
    if ($output -notmatch [regex]::Escape($marker)) {
        throw "Sonda neohlásila '$marker'"
    }
}
if ($output -match '  DIFF |DIRECT_DIFF|TIMING_DIFF') { throw 'Sonda našla rozdil.' }
if ($output -match '_POZOR') { throw 'Sonda pokazila hranici (POZOR).' }
Write-Output 'PROBE_SAFETY_TIERS_OK'
