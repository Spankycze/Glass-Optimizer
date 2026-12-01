$ErrorActionPreference = 'Stop'

# Dávka 100: klasifikace akcí a strážných seznamů odpovídá z jádra.
#
# Tři seznamy rozhodují o bezpečnosti, ne o rychlosti:
#   PrivilegedActions  - zda worker vůbec smí akci vzít s právy správce;
#   HandledActions     - kterou akci host gerçekten dispatchuje, tedy co smí
#                        privilegovaný volající požadovat;
#   CriticalService*   - které službě se nesahovat, podle identity i podřetězce.
# Hranice, která pouští elevovaný proces nebo odmítá zásah, musí být
# fail-closed - to je odůvodnění portu. Sonda měří a výsledek hlásí poctivě.
#
# Jednotkou parity je jeden verdikt nad jedním textem. Tři implementace běží
# nad týmiž vstupy:
#   Oracle   = managed pravidla přesně tak, jak stála před portem: ochrana
#              prázdného textu, `HashSet` s `OrdinalIgnoreCase`, ASCII větev s
#              ignore-case podřetězci a větev `ToLowerInvariant` + obyčejné
#              `Contains` pro text nad U+007F;
#   Wired    = produkční `RequiresElevation`, `IsHandledAction`,
#              `IsCriticalService`, tedy cesta už native-first s nedotčeným
#              managed fallbackem;
#   Answered = `RustNativeCore.TryRead*`, která říká, zda o vstup se jádro
#              postaralo. Bez ní by sonda prošla i nad jádrem, které tam vůbec
#              není - obě cesty by vracely týž verdikt.
#
# Okruh tabulek se kontroluje zvlášť: lokální kopie (34 + 38 + 38 + 16 jmen) se
# porovná oběma směry z množiny produkční, takže port nesmí převést jiná data,
# než která aplikace gerçekten drží.
#
# Jádro odpovídá jen text čistě ASCII. Důvod má sekce GUARD a je změřený:
# `OrdinalIgnoreCase` nad U+007F neskládá aritmeticky (na tomto runtime ani
# `ſ`->`S`, ani `ı`->`I`), a `IsCriticalService` si pro text mimo ASCII vybírá
# *jinou* větev, která naopak `ToLowerInvariant` skládá až k ASCII - jméno
# "DIS<U+212A>" tak managed bere jako kritické, kdežto ignore-case větev ne.
# Kde se dvě managed větve rozcházejí, nemá jádro na vybranou, a proto tam
# odpovídá managed; fail-closed je i za cenu, že se port někam nedostane.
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
using System.Reflection;
using System.Runtime.InteropServices;

public static class WorkerActionsProbe
{
    private const string Dll = @"__DLL__";
    private const string Core = @"__CORE__";
    private const int Limit = 1048575;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_action_requires_elevation(string action);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_action_is_handled(string action);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_service_is_critical(string name);

    // ---- Kopie tabulek oracle: přesně ta data, která drží produkce. ----
    private static readonly string[] Privileged =
    {
        "service-set", "service-set-batch", "feature-set", "debloat-remove",
        "debloat-restore",
        "repair-network", "repair-bad-tweaks", "default-guard-repair",
        "green-ethernet-disable", "interface-mtu-set", "sfc", "dism-repair",
        "ai-option", "tweak-set", "tweak-restore", "process-run",
        "intel-bluetooth-device-state", "windows-update-pause", "task-set",
        "task-set-batch", "usb-power-disable", "disconnected-usb-hid-remove",
        "startup-set", "startup-delete", "modernizer-adaptive",
        "modernizer-startup-apply", "modernizer-startup-restore",
        "modernizer-maintenance-apply", "modernizer-maintenance-restore",
        "modernizer-vendor-apply", "modernizer-vendor-restore",
        "modernizer-network-optimize", "modernizer-network-restore",
        "modernizer-retrim"
    };

    private static readonly string[] Handled =
    {
        "service-set", "service-set-batch", "debloat-remove", "debloat-restore",
        "repair-scan",
        "repair-network", "repair-bad-tweaks", "default-guard-repair",
        "green-ethernet-disable", "interface-mtu-set", "feature-set", "tweak-set",
        "tweak-restore", "process-run", "windows-update-pause", "task-set",
        "task-set-batch", "usb-power-disable", "intel-bluetooth-device-state",
        "disconnected-usb-hid-remove", "startup-set", "startup-delete",
        "modernizer-adaptive", "modernizer-startup-apply",
        "modernizer-startup-restore", "modernizer-maintenance-apply",
        "modernizer-maintenance-restore", "modernizer-vendor-apply",
        "modernizer-vendor-restore", "modernizer-network-optimize",
        "modernizer-network-restore", "modernizer-retrim", "sfc", "dism-repair",
        "ai-option", "stream-smoke", "delay-smoke", "selfdiag"
    };

    private static readonly string[] Denylist =
    {
        "RpcSs", "DcomLaunch", "RpcEptMapper", "PlugPlay", "Power", "EventLog",
        "Schedule", "Winmgmt", "W32Time", "Dhcp", "Dnscache", "NlaSvc", "Netman",
        "LanmanWorkstation", "LanmanServer", "BFE", "MpsSvc", "WinDefend",
        "WdNisSvc", "SecurityHealthService", "CryptSvc", "TrustedInstaller",
        "wuauserv", "UsoSvc", "BITS", "DoSvc", "msiserver", "AudioSrv",
        "AudioEndpointBuilder", "MMCSS", "StorSvc", "stornvme", "disk",
        "partmgr", "USBHUB3", "usbhub", "HidServ", "PawnIO"
    };

    private static readonly string[] Fragments =
    {
        "rpc", "storage", "stor", "disk", "nvme", "usb", "hid", "network",
        "defender", "security", "firewall", "update", "installer", "crypt",
        "eventlog", "audio"
    };

    private static HashSet<string> PrivilegedSet, HandledSet, DenylistSet;
    private static MethodInfo _requiresElevation, _isHandled, _isCritical;
    private static MethodInfo _tryElevation, _tryHandled, _tryCritical;

    private static int _differences, _answers, _declines, _accepted, _refused;
    private static readonly List<string> _report = new List<string>();

    public static string Run()
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        PrivilegedSet = new HashSet<string>(Privileged, StringComparer.OrdinalIgnoreCase);
        HandledSet = new HashSet<string>(Handled, StringComparer.OrdinalIgnoreCase);
        DenylistSet = new HashSet<string>(Denylist, StringComparer.OrdinalIgnoreCase);

        var core = Assembly.LoadFrom(Core);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type privilege = core.GetType("SpankyhoOptimizer.Services.WorkerPrivilegePolicy", true);
        Type host = core.GetType("SpankyhoOptimizer.Services.WorkerHostService", true);
        Type manager = core.GetType("SpankyhoOptimizer.Services.AiSystemResourceManagerService", true);
        Type facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);

        _requiresElevation = privilege.GetMethod("RequiresElevation", All);
        _isHandled = host.GetMethod("IsHandledAction", All);
        _isCritical = manager.GetMethod("IsCriticalService", All);
        _tryElevation = facade.GetMethod("TryReadWorkerActionRequiresElevation", All);
        _tryHandled = facade.GetMethod("TryReadWorkerActionIsHandled", All);
        _tryCritical = facade.GetMethod("TryReadAiServiceIsCritical", All);
        Line("WIRED RequiresElevation / IsHandledAction / IsCriticalService");

        VerifyTables(privilege, host, manager, All);
        Classify("ELEVATION", ActionCorpus(true), _requiresElevation, _tryElevation,
            delegate (string text)
            {
                return !string.IsNullOrWhiteSpace(text) && PrivilegedSet.Contains(text);
            });
        Classify("HANDLED", ActionCorpus(false), _isHandled, _tryHandled,
            delegate (string text) { return HandledSet.Contains(text); });
        Classify("CRITICAL", ServiceCorpus(), _isCritical, _tryCritical, IsCriticalOracle);
        Guard();
        Measure();
        Line("ANSWERS core=" + _answers + " declined=" + _declines);
        Line("TOTAL_DIFFERENCES " + _differences);
        bool meaningful = _differences == 0 && _accepted > 0 && _refused > 0 &&
            _answers > 0 && _declines > 0;
        Line(meaningful ? "PARITY_OK" : "PARITY_FAIL differences=" + _differences +
            " accepted=" + _accepted + " refused=" + _refused +
            " answers=" + _answers + " declines=" + _declines);
        return string.Join(Environment.NewLine, _report);
    }

    /// Produkční tabulky musí být ta samá data, která tvrdí oracle - jinak by
    /// port mohl převést jiný seznam, než jakou aplikace skutečně používá.
    /// `HashSet` nemá garantované pořadí, proto se srovnává množina oběma směry.
    private static void VerifyTables(Type privilege, Type host, Type manager, BindingFlags all)
    {
        Compare("PRIVILEGED",
            (ICollection<string>)privilege.GetField("PrivilegedActions", all).GetValue(null), Privileged);
        Compare("HANDLED",
            (ICollection<string>)host.GetField("HandledActions", all).GetValue(null), Handled);
        Compare("DENYLIST",
            (ICollection<string>)manager.GetField("CriticalServiceDenylist", all).GetValue(null), Denylist);
        Compare("FRAGMENTS",
            (IEnumerable<string>)manager.GetField("CriticalServiceFragments", all).GetValue(null), Fragments);
        int privilegedHandled = 0;
        foreach (string name in Privileged)
        {
            if (!HandledSet.Contains(name))
            {
                _differences++;
                Line("TABLE_DIFF privileged action is not dispatched: " + Show(name));
            }
            else privilegedHandled++;
        }
        Line("TABLE_COVERAGE privileged=" + privilegedHandled + "/" + Privileged.Length +
            " dispatched from core");
    }

    private static void Compare(string label, IEnumerable<string> production, string[] local)
    {
        var mine = new HashSet<string>(local, StringComparer.Ordinal);
        var theirs = new HashSet<string>(StringComparer.Ordinal);
        foreach (string item in production) theirs.Add(item);
        int differences = 0;
        if (theirs.Count != mine.Count)
        {
            differences++;
            Line("SIZE " + label + " production=" + theirs.Count + " oracle=" + mine.Count);
        }
        foreach (string item in theirs)
            if (!mine.Contains(item)) { differences++; Line("ONLY_PROD " + label + " " + Show(item)); }
        foreach (string item in mine)
            if (!theirs.Contains(item)) { differences++; Line("ONLY_ORACLE " + label + " " + Show(item)); }
        Line("TABLE " + label + " items=" + mine.Count + " differences=" + differences);
        _differences += differences;
    }

    // ---- Korpusy jmen. ----
    private static List<string> ActionCorpus(bool privileged)
    {
        var names = new List<string>();
        foreach (string name in Privileged)
        {
            names.Add(name);
            names.Add(name.ToUpperInvariant());
            names.Add(name.ToLowerInvariant());
        }
        foreach (string name in Handled)
        {
            names.Add(name);
            names.Add(name.ToUpperInvariant());
            if (!privileged) names.Add(name.ToLowerInvariant());
        }
        foreach (string name in new[] { "service-set", "sfc", "modernizer-retrim" })
        {
            names.Add(" " + name);
            names.Add(name + " ");
        }
        foreach (string form in UnknownForms()) names.Add(form);
        return names;
    }

    private static List<string> ServiceCorpus()
    {
        var names = new List<string>();
        foreach (string name in Denylist)
        {
            names.Add(name);
            names.Add(name.ToUpperInvariant());
            names.Add(name.ToLowerInvariant());
        }
        foreach (string fragment in Fragments)
        {
            names.Add("Dependent " + fragment + " Service");
            names.Add("Dependent " + fragment.ToUpperInvariant() + " Service");
        }
        names.Add("Windows Update Orchestrator Service");
        names.Add("RPC EP MAPPER");
        names.Add("nvme");
        foreach (string ordinary in new[] { "Spooler", "WlanSvc", "Themes", "SysMain",
            "DiagTrack", "MapsBroker", "XblAuthManager", "PrintNotify", "ProfSvc" })
            names.Add(ordinary);
        foreach (string form in UnknownForms()) names.Add(form);
        return names;
    }

    private static string[] UnknownForms() => new[]
    {
        "", " ", "  \t ", "\t", "\n", "\u00a0", "\u200b", "unknown-action",
        "sfc ", "-service-set", "service-set-neni-akce", "RpcSs-neni-sluzba"
    };

    /// Tělo `IsCriticalService` tak, jak stálo před portem: seznam identit, pak
    /// ASCII větev s ignore-case podřetězci, pak `ToLowerInvariant` pro text nad
    /// U+007F a obyčejné `Contains`.
    private static bool IsCriticalOracle(string name)
    {
        if (DenylistSet.Contains(name)) return true;
        bool ascii = true;
        foreach (char unit in name)
            if (unit > '\x7f') { ascii = false; break; }
        if (ascii)
        {
            foreach (string fragment in Fragments)
                if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        string lower = name.ToLowerInvariant();
        foreach (string fragment in Fragments)
            if (lower.Contains(fragment, StringComparison.Ordinal)) return true;
        return false;
    }

    private delegate bool Oracle(string text);

    /// Jeden verdikt nad jedním textem: oracle, produkční cesta, a když o text
    /// se postaralo jádro, i jeho odpověď.
    private static void Classify(string label, List<string> names,
        MethodInfo wired, MethodInfo tryRead, Oracle oracle)
    {
        int rows = 0, coreRows = 0, trueVerdicts = 0, falseVerdicts = 0;
        foreach (string name in names)
        {
            rows++;
            string expected = oracle(name) ? "true" : "false";
            string production;
            try
            {
                production = (bool)wired.Invoke(null, new object[] { name }) ? "true" : "false";
            }
            catch (TargetInvocationException failure)
            {
                production = failure.InnerException.GetType().Name;
            }
            if (expected == "true") trueVerdicts++; else falseVerdicts++;
            if (expected != production)
            {
                _differences++;
                Line("DIFF " + label + " name=" + Show(name) + " oracle=" + expected +
                    " wired=" + production);
            }

            object[] answered = { name, false };
            if (!(bool)tryRead.Invoke(null, answered)) { _declines++; continue; }
            coreRows++;
            _answers++;
            string core = (bool)answered[1] ? "true" : "false";
            if (core != expected)
            {
                _differences++;
                Line("DIFF " + label + "-CORE name=" + Show(name) + " oracle=" + expected +
                    " core=" + core);
            }
        }
        _accepted += trueVerdicts;
        _refused += falseVerdicts;
        Line(label + " rows=" + rows + " core_rows=" + coreRows +
            " true=" + trueVerdicts + " false=" + falseVerdicts);
    }

    /// Hazardy, které port musí ukázat, ne jen schovat.
    private static void Guard()
    {
        // 1) NUL: LPWStr se usekne na vnitřní nule, takže by jádro vidělo
        //    jmeno, ktere managed vynecha. Produkční předměstí takovy text
        //    odmítne - to je straz, kterou sekce doklada.
        var nulBearing = new[] { "sfc\0junk", "service-set\0", "\0", "unknown\0action" };
        int refused = 0, wouldDiffer = 0;
        foreach (string text in nulBearing)
        {
            object[] cells = { text, false };
            bool answered = (bool)_tryElevation.Invoke(null, cells);
            int raw = spanky_worker_action_requires_elevation(text);
            bool managed = PrivilegedSet.Contains(text);
            if (!answered) refused++;
            else { _differences++; Line("GUARD NUL ANSWERED " + Show(text)); }
            if ((raw == 1) != managed)
            {
                wouldDiffer++;
                Line("GUARD NUL text=" + Show(text) + " raw=" + raw + " managed=" + managed);
            }
        }
        Line("GUARD NUL refused=" + refused + "/" + nulBearing.Length +
            " core_would_differ=" + wouldDiffer);

        // 2) ASCII brána u seznamů jmen: jméno nad U+007F nemůže jádro nikdy
        //    trefit, protože tabulka je celá ASCII. Změřeno na tomto runtime,
        //    že `OrdinalIgnoreCase` nesloží ni `ſ` na `S`, ni `ı` na `I` -
        //    tedy ani managed pro takové jméno odpoví nepravdou. Brána tedy
        //    u členství nic neztrácí; drží se proto, že skládání mimo ASCII
        //    není aritmetika a jádro ho přebírat nemusí.
        var foldable = new[] { "ſfc", "ſervice-ſet", "ſtartup-ſet", "hıd" };
        int declinedFold = 0, asciiFoldWouldMislead = 0;
        foreach (string text in foldable)
        {
            object[] cells = { text, false };
            if ((bool)_tryElevation.Invoke(null, cells))
            {
                _differences++;
                Line("GUARD FOLD ANSWERED " + Show(text));
            }
            else declinedFold++;
            bool managed = PrivilegedSet.Contains(text);
            bool asciiFold = AsciiFoldContains(Privileged, text);
            bool wired = (bool)_requiresElevation.Invoke(null, new object[] { text });
            if (wired != managed)
            {
                _differences++;
                Line("GUARD FOLD wired left the managed answer " + Show(text));
            }
            if (asciiFold != managed)
            {
                asciiFoldWouldMislead++;
                Line("GUARD FOLD text=" + Show(text) + " ascii_fold=" + asciiFold +
                    " managed=" + managed);
            }
        }
        Line("GUARD FOLD declined=" + declinedFold + "/" + foldable.Length +
            " ascii_fold_would_mislead=" + asciiFoldWouldMislead);

        // 3) Dvě větve managed `IsCriticalService` se nad U+007F skutečně
        //    rozcházejí - změřeno: `ToLowerInvariant` rozloží KELVIN SIGN
        //    (U+212A) na ASCII "k", takže větev pro text mimo ASCII najde
        //    podřetězec "disk", kdežto ignore-case větev ne. Jádro by muselo
        //    vybrat jednu z nich, a proto nad U+007F mlčí. Naopak `ı` a `ſ` se
        //    `OrdinalIgnoreCase` na ASCII složí NEmění (změřeno), takže u
        //    seznamů jmen brána nic neztratila - jen si to netroufá tvrdit.
        var services = new[] { "DIS\u212A", "hıd", "ſtorage", "rpc\u00a0",
            "Eventlog\u0131", "network\u0131ng", "İnstaller" };
        int declinedService = 0, branchDisagreement = 0;
        foreach (string text in services)
        {
            object[] cells = { text, false };
            if ((bool)_tryCritical.Invoke(null, cells))
            {
                _differences++;
                Line("GUARD BRANCH ANSWERED " + Show(text));
            }
            else declinedService++;
            bool ignoreCaseBranch = false;
            foreach (string fragment in Fragments)
                if (text.Contains(fragment, StringComparison.OrdinalIgnoreCase)) ignoreCaseBranch = true;
            bool managed = IsCriticalOracle(text);
            if (ignoreCaseBranch != managed)
            {
                branchDisagreement++;
                Line("GUARD BRANCH text=" + Show(text) + " ignore_case=" + ignoreCaseBranch +
                    " managed=" + managed);
            }
            bool wired = (bool)_isCritical.Invoke(null, new object[] { text });
            if (wired != managed)
            {
                _differences++;
                Line("GUARD BRANCH wired left the managed answer " + Show(text));
            }
        }
        Line("GUARD BRANCH declined=" + declinedService + "/" + services.Length +
            " managed_branches_disagree=" + branchDisagreement);

        // 4) null pointer: uzatvreni i na urovni ABI, zadny vyjimkovy vystup.
        int nullElevation = spanky_worker_action_requires_elevation(null);
        int nullHandled = spanky_worker_action_is_handled(null);
        int nullCritical = spanky_ai_service_is_critical(null);
        Line("GUARD NULL elevation=" + nullElevation + " handled=" + nullHandled +
            " critical=" + nullCritical);
        if (nullElevation >= 0 || nullHandled >= 0 || nullCritical >= 0)
        {
            _differences++;
            Line("GUARD NULL answered instead of declining");
        }
        object[] nullCell = { null, false };
        if ((bool)_tryElevation.Invoke(null, nullCell) || (bool)_tryCritical.Invoke(null, nullCell))
        {
            _differences++;
            Line("GUARD NULL prelude accepted a missing text");
        }

        // 5) Čtecí strop: přesně na limitu jádro odpoví, o znak dál už ne.
        object[] inside = { new string('x', Limit), false };
        object[] outside = { new string('x', Limit + 1), false };
        bool insideAnswered = (bool)_tryHandled.Invoke(null, inside);
        bool outsideAnswered = (bool)_tryHandled.Invoke(null, outside);
        Line("GUARD LIMIT at=" + (insideAnswered ? "answered" : "declined") +
            " over=" + (outsideAnswered ? "answered" : "declined"));
        if (!insideAnswered || outsideAnswered)
        {
            _differences++;
            Line("GUARD LIMIT unexpected boundary");
        }
        // Jméno za stropem musí i přesto dopadovat na managed pravdu.
        string hugeCritical = new string('x', Limit + 1) + "rpc";
        object[] hugeCell = { hugeCritical, false };
        bool hugeAnswered = (bool)_tryCritical.Invoke(null, hugeCell);
        bool hugeManaged = IsCriticalOracle(hugeCritical);
        bool hugeWired = (bool)_isCritical.Invoke(null, new object[] { hugeCritical });
        Line("GUARD LIMIT huge_answered=" + hugeAnswered + " managed=" + hugeManaged +
            " wired=" + hugeWired);
        if (hugeManaged != hugeWired)
        {
            _differences++;
            Line("GUARD LIMIT huge text lost the managed verdict");
        }

        // 6) Ochrana proti prázdnému textu v `RequiresElevation` nemůže změnit
        //    verdikt: žádné jméno seznamu není mezera a členství se ptá celého
        //    textu. Sonda to počítá, aby port nemusil nechat hlídat nic navíc.
        //    Mezery mimo ASCII (NBSP, zero-width space) déjàdro odmítá - i tam
        //    ale managed odpoví nepravdou, takže stráž zůstává zbytečná.
        int inert = 0, answeredBlank = 0, declinedBlank = 0;
        foreach (string form in new[] { "", " ", "  \t ", "\t", "\n", "\u00a0\u00a0", "\u200b" })
        {
            if (PrivilegedSet.Contains(form) || HandledSet.Contains(form))
            {
                _differences++;
                Line("GUARD WHITESPACE " + Show(form) + " is a listed name");
            }
            else inert++;
            bool managed = !string.IsNullOrWhiteSpace(form) && PrivilegedSet.Contains(form);
            bool wired = (bool)_requiresElevation.Invoke(null, new object[] { form });
            if (managed || wired)
            {
                _differences++;
                Line("GUARD WHITESPACE verdict changed for " + Show(form));
            }
            object[] cells = { form, false };
            if ((bool)_tryElevation.Invoke(null, cells))
            {
                answeredBlank++;
                if ((bool)cells[1])
                {
                    _differences++;
                    Line("GUARD WHITESPACE core answered true for " + Show(form));
                }
            }
            else declinedBlank++;
        }
        Line("GUARD WHITESPACE inert_forms=" + inert + " core_answered=" + answeredBlank +
            " core_declined=" + declinedBlank);

        // 7) Jméno mimo seznam je verdikt ne odmítnutí: jádro musí odpovědět
        //    nepravdou, jinak by Cada padala na managed cestu zbytecne.
        int verdicts = 0;
        foreach (string form in new[] { "unknown-action", "service-set-neni-akce", "RpcSs-neni-sluzba", "" })
        {
            object[] cells = { form, false };
            if ((bool)_tryHandled.Invoke(null, cells) && !(bool)cells[1]) verdicts++;
            else
            {
                _differences++;
                Line("GUARD VERDICT " + Show(form) + " answered=" + cells[1] +
                    " or was declined");
            }
        }
        Line("GUARD VERDICT unknown_names_answered=" + verdicts);
    }

    private static void Measure()
    {
        var rows = ActionCorpus(true);
        for (int pass = 1; pass <= 2; pass++)
        {
            int hits = 0;
            var managedWatch = Stopwatch.StartNew();
            foreach (string name in rows)
            {
                if (!string.IsNullOrWhiteSpace(name) && PrivilegedSet.Contains(name)) hits++;
                if (HandledSet.Contains(name)) hits++;
            }
            managedWatch.Stop();

            var coreWatch = Stopwatch.StartNew();
            foreach (string name in rows)
            {
                spanky_worker_action_requires_elevation(name);
                spanky_worker_action_is_handled(name);
            }
            coreWatch.Stop();

            var wiredWatch = Stopwatch.StartNew();
            foreach (string name in rows)
            {
                _requiresElevation.Invoke(null, new object[] { name });
                _isHandled.Invoke(null, new object[] { name });
            }
            wiredWatch.Stop();

            if (pass == 2)
                Line("TIMINGS pass2 rows=" + rows.Count + " hits=" + hits +
                    " managed=" + Ms(managedWatch) + "ms core=" + Ms(coreWatch) +
                    "ms wired=" + Ms(wiredWatch) + "ms ratio_managed_core=" +
                    (managedWatch.Elapsed.TotalMilliseconds / coreWatch.Elapsed.TotalMilliseconds).ToString("0.00") + "x");
        }
    }

    /// Členství jen s ASCII skládáním, tedy to, co dělá jádro: písmeno mimo
    /// ASCII zůstává samo do sebe, takže se Unicode-směs rovnat nedá.
    private static bool AsciiFoldContains(string[] names, string text)
    {
        foreach (string name in names)
        {
            if (name.Length != text.Length) continue;
            bool equal = true;
            for (int i = 0; i < name.Length; i++)
                if (AsciiUpper(name[i]) != AsciiUpper(text[i])) { equal = false; break; }
            if (equal) return true;
        }
        return false;
    }

    private static char AsciiUpper(char unit) =>
        unit < '\x80' ? char.ToUpperInvariant(unit) : unit;

    private static string Ms(Stopwatch watch) => watch.Elapsed.TotalMilliseconds.ToString("0.000");

    private static string Show(string text)
    {
        if (text == null) return "<null>";
        if (text.Length > 24) text = text[..24] + "...";
        return "\"" + text.Replace("\r", "\\r").Replace("\n", "\\n")
                          .Replace("\0", "\\0").Replace("\"", "'") + "\"";
    }

    private static void Line(string text) => _report.Add(text);
}
'@

$source = $source.Replace('__DLL__', $dllPath).Replace('__CORE__', $coreDll)
Add-Type -Language CSharp -TypeDefinition $source | Out-Null

$result = [WorkerActionsProbe]::Run()
Write-Host $result
if ($result -notmatch 'PARITY_OK') { throw 'Klasifikace akcí a strážných seznamů se nad korporusem neshodla.' }
