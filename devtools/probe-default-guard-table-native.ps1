$ErrorActionPreference = 'Stop'

# Dávka 99: rozhodovací tabulka Default Guardu odpovídá z jádra.
#
# WindowsDefaultGuardService je jediné místo, které řekne, že nalezená hodnota
# registru je odchylka od výchozího stavu Windows a má se vrátit. Verdikt
# ovládá dva zásahy: smazání nebo přepsat hodnoty pod HKLM a okruh skupin,
# které worker smí vzít s právy správce. Hranice, která pouští zápis do
# strojové větve registru, musí být fail-closed - to je odůvodnění portu,
# ne zrychlení (sonda měří a výsledek hlásí poctivě).
#
# Jednotkou parity je jeden verdikt nad trojicí (pravidlo, druh hodnoty,
# hodnota). Tři implementace běží nad týmiž vstupy:
#   Oracle   = managed pravidla přesně tak, jak stála před portem, přepsaná
#              zde včetně odrážení typu přes `Convert` a výjimky;
#   Wired    = produkční `ShouldRestore`, `IsExpectedKind`,
#              `RestoresByRemovingValue` a `NeedsAdministrator`, tedy cesta už
#              native-first včetně nedotčeného managed fallbacku;
#   Answered = `RustNativeCore.TryReadDefaultGuard*`, která říká, zda o vstup
#              se jádro postaralo. Bez ní by sonda prošla i nad jádrem, které
#              tam vůbec není - obě cesty by vracely týž verdikt.
#
# Okruh pravidel se kontroluje zvlášť: lokální kopie tabulky (11 řádků, 8
# skupin) se pole po poli srovná s tabulkou produkční, takže port nesmí
# převést jiná data, než která aplikace gerçekten drží.
#
# Produkční předměstí pouští přes hranici jen dvojice (hodnota, druh), které
# může vyrobit registru: absence, text pod druhem STRING a číslo pod druhem
# DWORD. Důvod má sekce TYPED_GUARD - přes FFI leze vykreslený text a číslo
# druhu, nikdy CLR typ, takže text "-1" pod druhem DWORD by v jádře vypadal
# jako celočíselná -1, na kterou se `SvcHostSplitThresholdInKB` vrací.
#
# Časové měření je kontrola, ne odůvodnění: verdikt se počítá pro každou
# položku inventury a vždy před samotným zápisem.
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
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

public static class DefaultGuardProbe
{
    private const string Dll = @"__DLL__";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_expected_kind(string name);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_restores_by_removing(string name);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_needs_administrator(string group);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_should_restore(string name, int kind, string value);

    private sealed class LocalRule
    {
        public string GroupId;
        public string Name;
        public bool Machine;
        public string BadValue;
        public int? BadAtMost;
        public bool AnyOverride;
    }

    // ---- Tabulka oracle: 11 pravidel tak, jak je drží produkce. ----
    private static readonly LocalRule[] Table =
    {
        new LocalRule { GroupId = "app-shutdown", Name = "AutoEndTasks", Machine = false, BadValue = "1", BadAtMost = null, AnyOverride = false },
        new LocalRule { GroupId = "app-shutdown", Name = "HungAppTimeout", Machine = false, BadValue = null, BadAtMost = 2000, AnyOverride = false },
        new LocalRule { GroupId = "app-shutdown", Name = "WaitToKillAppTimeout", Machine = false, BadValue = null, BadAtMost = 2000, AnyOverride = false },
        new LocalRule { GroupId = "service-shutdown", Name = "WaitToKillServiceTimeout", Machine = true, BadValue = null, BadAtMost = 4999, AnyOverride = false },
        new LocalRule { GroupId = "gpu-tdr", Name = "TdrDelay", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = true },
        new LocalRule { GroupId = "fullscreen", Name = "GameDVR_FSEBehaviorMode", Machine = false, BadValue = "2", BadAtMost = null, AnyOverride = false },
        new LocalRule { GroupId = "gpu-priority", Name = "GPU Priority", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = false },
        new LocalRule { GroupId = "memory-defaults", Name = "DisablePagingExecutive", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = false },
        new LocalRule { GroupId = "memory-defaults", Name = "LargeSystemCache", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = false },
        new LocalRule { GroupId = "memory-defaults", Name = "SvcHostSplitThresholdInKB", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = true },
        new LocalRule { GroupId = "mmcss-defaults", Name = "SystemResponsiveness", Machine = true, BadValue = null, BadAtMost = null, AnyOverride = false },
    };

    private static readonly string[] KnownGroups =
    {
        "app-shutdown", "service-shutdown", "gpu-tdr", "fullscreen",
        "gpu-priority", "memory-defaults", "mmcss-defaults", "green-ethernet"
    };

    // RegistryValueKind: Unknown 0, String 1, ExpandString 2, Binary 3,
    // DWord 4, QWord 5, MultiString 6, None 7. null značí „druh neznámý“.
    private static readonly int?[] KindColumns =
        new int?[] { null, 0, 1, 2, 3, 4, 5, 6, 7 };

    private static MethodInfo _shouldRestore;
    private static MethodInfo _isExpectedKind;
    private static MethodInfo _restoresByRemoving;
    private static MethodInfo _needsAdministrator;
    private static MethodInfo _tryShouldRestore;
    private static MethodInfo _tryExpectedKind;
    private static MethodInfo _tryRestoresByRemoving;
    private static MethodInfo _tryNeedsAdministrator;
    private static Array _productionRules;
    private static Type _kindNullable;
    private static Type _kindEnum;

    private static int _differences;
    private static int _answers;
    private static int _declines;
    private static int _accepted;
    private static int _refused;
    private static readonly List<string> _report = new List<string>();

    public static string Run(string corePath)
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        var core = Assembly.LoadFrom(corePath);
        var guard = core.GetType("SpankyhoOptimizer.Services.WindowsDefaultGuardService", true);
        var facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        _shouldRestore = guard.GetMethod("ShouldRestore", All);
        _isExpectedKind = guard.GetMethod("IsExpectedKind", All);
        _restoresByRemoving = guard.GetMethod("RestoresByRemovingValue", All);
        _needsAdministrator = guard.GetMethod("NeedsAdministrator", All);
        _tryShouldRestore = facade.GetMethod("TryReadDefaultGuardShouldRestore", All);
        _tryExpectedKind = facade.GetMethod("TryReadDefaultGuardExpectedKind", All);
        _tryRestoresByRemoving = facade.GetMethod("TryReadDefaultGuardRestoresByRemoving", All);
        _tryNeedsAdministrator = facade.GetMethod("TryReadDefaultGuardNeedsAdministrator", All);
        _productionRules = (Array)guard.GetField("Rules", All).GetValue(null);
        int groupCount = ((Array)guard.GetField("AvailableGroups", All).GetValue(null)).Length;
        // Parametr `RegistryValueKind? kind` si nechám vyčerpat z reflexe,
        // aby sonda stavěla stejný typ jako produkce, ne domýšlený náhradek.
        _kindNullable = _shouldRestore.GetParameters()[2].ParameterType;
        _kindEnum = Nullable.GetUnderlyingType(_kindNullable);
        Line("WIRED " + guard.Name + ".ShouldRestore/IsExpectedKind/RestoresByRemovingValue/NeedsAdministrator");

        VerifyTable(groupCount);
        RestoreMatrix();
        KindMatrix();
        RemovalAndAdmin();
        TypedGuardHolds();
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

    /// Produkční tabulka musí být ta samá data, která tvrdí oracle - jinak by
    /// port mohl převést jinou tabulku, než jakou aplikace skutečně používá.
    private static void VerifyTable(int groupCount)
    {
        int differences = 0;
        if (_productionRules.Length != Table.Length || groupCount != KnownGroups.Length)
        {
            differences++;
            Line("TABLE_SIZE production=" + _productionRules.Length + " oracle=" + Table.Length +
                " groups=" + groupCount);
        }
        for (int i = 0; i < Math.Min(_productionRules.Length, Table.Length); i++)
        {
            object rule = _productionRules.GetValue(i);
            LocalRule local = Table[i];
            string groupId = (string)Get(rule, "GroupId");
            string name = (string)Get(rule, "Name");
            bool machine = Get(rule, "Hive").ToString() == "LocalMachine";
            string badValue = (string)Get(rule, "BadValue");
            int? badAtMost = (int?)Get(rule, "BadAtMost");
            bool anyOverride = (bool)Get(rule, "AnyOverride");
            if (groupId != local.GroupId || name != local.Name || machine != local.Machine ||
                badValue != local.BadValue || badAtMost != local.BadAtMost ||
                anyOverride != local.AnyOverride)
            {
                differences++;
                Line("TABLE_DIFF row=" + i + " production=" + groupId + "/" + name + "/" + machine +
                    "/" + Show(badValue) + "/" + badAtMost + "/" + anyOverride +
                    " oracle=" + local.GroupId + "/" + local.Name + "/" + local.Machine +
                    "/" + Show(local.BadValue) + "/" + local.BadAtMost + "/" + local.AnyOverride);
            }
        }
        Line("TABLE rules=" + _productionRules.Length + " groups=" + groupCount +
            " differences=" + differences);
        _differences += differences;
    }

    // ---- Matice verdiktů: pravidlo x druh hodnoty x tvar hodnoty. ----
    private static void RestoreMatrix()
    {
        List<object> shapes = ValueShapes();
        int rows = 0, eligible = 0, coreChecked = 0, threw = 0;
        for (int i = 0; i < Table.Length; i++)
        {
            LocalRule local = Table[i];
            object rule = _productionRules.GetValue(i);
            foreach (int? kind in KindColumns)
                foreach (object raw in shapes)
                {
                    rows++;
                    string oracle = ShouldRestoreOracle(local, raw, kind);
                    string wired = WiredShouldRestore(rule, raw, kind);
                    if (oracle == "true") _accepted++;
                    else if (oracle == "false") _refused++;
                    else threw++;
                    if (oracle != wired)
                    {
                        _differences++;
                        Line("DIFF restore name=" + Show(local.Name) + " kind=" + KindLabel(kind) +
                            " value=" + Describe(raw) + " oracle=" + oracle + " wired=" + wired);
                    }

                    // Jádro se porovnává jen tam, kde smí odpovědět i produkce.
                    if (!Eligible(raw, kind)) continue;
                    eligible++;
                    object[] cells = { local.Name, kind.HasValue ? kind.Value : -1,
                        RenderedValue(raw), false };
                    bool judged = (bool)_tryShouldRestore.Invoke(null, cells);
                    if (!judged) { _declines++; continue; }
                    _answers++;
                    coreChecked++;
                    string core = (bool)cells[3] ? "true" : "false";
                    if (core != oracle)
                    {
                        _differences++;
                        Line("DIFF restore-core name=" + Show(local.Name) + " kind=" + KindLabel(kind) +
                            " value=" + Describe(raw) + " oracle=" + oracle + " core=" + core);
                    }
                }
        }
        Line("RESTORE rows=" + rows + " accepted=" + _accepted + " refused=" + _refused +
            " raised=" + threw + " eligible=" + eligible + " core_checked=" + coreChecked);
    }

    private static void KindMatrix()
    {
        int cells = 0, differences = 0, answered = 0;
        foreach (LocalRule local in Table)
        {
            object rule = _productionRules.GetValue(Array.IndexOf(Table, local));
            for (int kind = 0; kind <= 7; kind++)
            {
                cells++;
                bool expected = IsExpectedKindOracle(local, kind);
                object boxedKind = Activator.CreateInstance(_kindNullable,
                    Enum.ToObject(_kindEnum, kind));
                bool wired = (bool)_isExpectedKind.Invoke(null, new object[] { rule, boxedKind });
                if (expected != wired)
                {
                    differences++;
                    Line("DIFF kind name=" + Show(local.Name) + " kind=" + kind +
                        " oracle=" + expected + " wired=" + wired);
                }
                object[] facadeCells = { local.Name, 0 };
                if ((bool)_tryExpectedKind.Invoke(null, facadeCells))
                {
                    answered++;
                    _answers++;
                    if ((int)facadeCells[1] != ExpectedKindNumber(local))
                    {
                        differences++;
                        Line("DIFF kind-core name=" + Show(local.Name) + " oracle=" +
                            ExpectedKindNumber(local) + " core=" + facadeCells[1]);
                    }
                }
                else _declines++;
            }

            // Název, který v tabulce není, musí padnout na managed cestu.
            object[] unknown = { local.Name + "-neni-pravidlo", 0 };
            if ((bool)_tryExpectedKind.Invoke(null, unknown))
            {
                differences++;
                Line("DIFF kind-core answered for unknown name " + Show(local.Name + "-neni-pravidlo"));
            }
        }
        _differences += differences;
        Line("KIND cells=" + cells + " core_answered=" + answered + " differences=" + differences);
    }

    private static void RemovalAndAdmin()
    {
        int differences = 0, removalTrue = 0, adminTrue = 0;
        for (int i = 0; i < Table.Length; i++)
        {
            LocalRule local = Table[i];
            object rule = _productionRules.GetValue(i);
            bool expected = RestoresByRemovingOracle(local);
            bool wired = (bool)_restoresByRemoving.Invoke(null, new object[] { rule });
            object[] cells = { local.Name, false };
            if ((bool)_tryRestoresByRemoving.Invoke(null, cells))
            {
                _answers++;
                if ((bool)cells[1] != expected)
                {
                    differences++;
                    Line("DIFF removal-core name=" + Show(local.Name) + " oracle=" + expected +
                        " core=" + cells[1]);
                }
            }
            else _declines++;
            if (expected != wired)
            {
                differences++;
                Line("DIFF removal name=" + Show(local.Name) + " oracle=" + expected + " wired=" + wired);
            }
            if (expected) removalTrue++;

            object[] unknown = { local.Name + "-neni-pravidlo", false };
            if ((bool)_tryRestoresByRemoving.Invoke(null, unknown))
            {
                differences++;
                Line("DIFF removal-core answered for unknown name");
            }
        }

        var probes = new List<string>(KnownGroups);
        probes.Add("green-ethernet-extra");
        probes.Add("");
        probes.Add("GPU-PRIORITY");
        probes.Add("gpu-priority ");
        probes.Add("app-shutdown\u00a0");
        foreach (string group in probes)
        {
            bool expected = NeedsAdministratorOracle(group);
            bool wired = (bool)_needsAdministrator.Invoke(null, new object[] { group });
            object[] cells = { group, false };
            if ((bool)_tryNeedsAdministrator.Invoke(null, cells))
            {
                _answers++;
                if ((bool)cells[1] != expected)
                {
                    differences++;
                    Line("DIFF admin-core group=" + Show(group) + " oracle=" + expected +
                        " core=" + cells[1]);
                }
            }
            else _declines++;
            if (expected != wired)
            {
                differences++;
                Line("DIFF admin group=" + Show(group) + " oracle=" + expected + " wired=" + wired);
            }
            if (expected) adminTrue++;
        }
        _differences += differences;
        Line("REMOVAL rows=" + Table.Length + " by_removal=" + removalTrue + " differences=" + differences);
        Line("ADMIN groups=" + probes.Count + " elevated=" + adminTrue);
    }

    /// Dvojice (hodnota, druh), kterou produkce nepustí přes hranici, protože
    /// CLR typ se za ní nevejdeme. Produkční cesta musí odpovědět jako oracle i
    /// přesto, že jádro by na stejný dotaz odpovědělo jinak.
    private static void TypedGuardHolds()
    {
        var hazards = new (string Name, int Kind, object Raw)[]
        {
            ("SvcHostSplitThresholdInKB", 4, "-1"),
            ("SvcHostSplitThresholdInKB", 4, (object)(-1)),
            ("SvcHostSplitThresholdInKB", 1, (object)(-1)),
            ("GPU Priority", 4, "8"),
            ("GameDVR_FSEBehaviorMode", 4, "2"),
            ("WaitToKillServiceTimeout", 4, "6000"),
            ("AutoEndTasks", 4, "1"),
            ("TdrDelay", 1, "10"),
        };
        int held = 0, coreWouldDiffer = 0;
        foreach (var hazard in hazards)
        {
            LocalRule local = FindRule(hazard.Name);
            object rule = _productionRules.GetValue(Array.IndexOf(Table, local));
            string oracle = ShouldRestoreOracle(local, hazard.Raw, hazard.Kind);
            string wired = WiredShouldRestore(rule, hazard.Raw, hazard.Kind);
            int core = spanky_default_guard_should_restore(hazard.Name, hazard.Kind,
                hazard.Raw switch { null => null, string text => text,
                    int number => number.ToString(CultureInfo.InvariantCulture), _ => null });
            bool agrees = oracle == wired;
            bool naiveDiffers = core >= 0 && (core == 1 ? "true" : "false") != oracle;
            if (agrees) held++;
            else _differences++;
            if (naiveDiffers) coreWouldDiffer++;
            Line("TYPED_GUARD name=" + Show(hazard.Name) + " kind=" + hazard.Kind +
                " value=" + Describe(hazard.Raw) + " oracle=" + oracle + " wired=" + wired +
                " core=" + core + (agrees ? " held" : " BROKEN"));
        }
        Line("TYPED_GUARD held=" + held + "/" + hazards.Length +
            " core_would_differ=" + coreWouldDiffer);
    }

    private static void Measure()
    {
        List<object> shapes = ValueShapes();
        var rows = new List<(LocalRule Rule, object Raw, int? Kind)>();
        foreach (LocalRule local in Table)
            foreach (int? kind in KindColumns)
                foreach (object raw in shapes)
                    rows.Add((local, raw, kind));

        for (int pass = 1; pass <= 2; pass++)
        {
            var oracleWatch = Stopwatch.StartNew();
            foreach (var (rule, raw, kind) in rows) ShouldRestoreOracle(rule, raw, kind);
            oracleWatch.Stop();

            var coreWatch = Stopwatch.StartNew();
            foreach (var (rule, raw, kind) in rows)
            {
                spanky_default_guard_should_restore(rule.Name, kind.HasValue ? kind.Value : -1,
                    RenderedValue(raw));
                spanky_default_guard_expected_kind(rule.Name);
                spanky_default_guard_restores_by_removing(rule.Name);
            }
            coreWatch.Stop();

            var wiredWatch = Stopwatch.StartNew();
            for (int i = 0; i < rows.Count; i++)
            {
                WiredShouldRestore(_productionRules.GetValue(i % Table.Length),
                    rows[i].Raw, rows[i].Kind);
            }
            wiredWatch.Stop();

            if (pass == 2)
                Line("TIMINGS pass2 rows=" + rows.Count +
                    " managed=" + Ms(oracleWatch) + "ms core=" + Ms(coreWatch) +
                    "ms wired=" + Ms(wiredWatch) + "ms ratio_managed_core=" +
                    (oracleWatch.Elapsed.TotalMilliseconds / coreWatch.Elapsed.TotalMilliseconds).ToString("0.00") + "x");
        }
    }

    private static string Ms(Stopwatch watch) => watch.Elapsed.TotalMilliseconds.ToString("0.000");

    /// Dvojice, kterou registru muze realmente vyrobit: absence, text pod
    /// druhem STRING, nebo cislo pod druhem DWORD.
    private static bool Eligible(object raw, int? kind) =>
        raw == null
        || raw is string && kind == 1
        || raw is int && kind == 4;

    /// Vykreslená hodnota přesně tak, jak ji produkční předměstí posílá:
    /// absence je null pointer, string jde jako string, int jako invariantní
    /// desetinný zápis, cokoliv dalšího už přes hranici nejde.
    private static string RenderedValue(object raw) => raw switch
    {
        null => null,
        string text => text,
        int number => number.ToString(CultureInfo.InvariantCulture),
        _ => null
    };

    private static string WiredShouldRestore(object rule, object raw, int? kindNumber)
    {
        object kind = kindNumber.HasValue
            ? Activator.CreateInstance(_kindNullable, Enum.ToObject(_kindEnum, kindNumber.Value))
            : Activator.CreateInstance(_kindNullable);
        try
        {
            return (bool)_shouldRestore.Invoke(null, new object[] { rule, raw, kind }) ? "true" : "false";
        }
        catch (TargetInvocationException failure)
        {
            return failure.InnerException.GetType().Name;
        }
    }

    private static string ShouldRestoreOracle(LocalRule rule, object raw, int? kind)
    {
        try
        {
            return OracleBody(rule, raw, kind) ? "true" : "false";
        }
        catch (Exception failure)
        {
            return failure.GetType().Name;
        }
    }

    // Tělo zkopírované ze zdroje před portem, včetně pořadí ochran.
    private static bool OracleBody(LocalRule rule, object raw, int? kind)
    {
        if (raw == null || kind == null || !IsExpectedKindOracle(rule, kind.Value)) return false;
        if (rule.GroupId == "app-shutdown")
            return kind == 1; // Known user override; Windows uses missing value.
        if (rule.GroupId == "gpu-tdr")
            return kind == 4; // Driver timeout override, normally REG_DWORD.
        if (rule.Name == "SvcHostSplitThresholdInKB")
            return raw is int threshold && unchecked((uint)threshold) == uint.MaxValue;
        if (rule.GroupId == "service-shutdown")
            return kind == 1 &&
                !string.Equals(Convert.ToString(raw, CultureInfo.InvariantCulture), "5000", StringComparison.Ordinal);
        if (rule.AnyOverride) return kind == 4;
        if (rule.GroupId == "fullscreen" && kind != 4) return false;
        if (rule.GroupId is "gpu-priority" or "mmcss-defaults" or "memory-defaults")
        {
            if (kind != 4) return false;
            long expected = rule.GroupId switch
            {
                "gpu-priority" => 8,
                "mmcss-defaults" => 20,
                _ => 0
            };
            return Convert.ToInt64(raw, CultureInfo.InvariantCulture) != expected;
        }
        string text = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (rule.BadValue != null) return string.Equals(text, rule.BadValue, StringComparison.Ordinal);
        return rule.BadAtMost.HasValue &&
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) &&
            ms >= 0 && ms <= rule.BadAtMost;
    }

    private static bool IsExpectedKindOracle(LocalRule rule, int kind) =>
        rule.GroupId is "app-shutdown" or "service-shutdown" ? kind == 1 : kind == 4;

    private static int ExpectedKindNumber(LocalRule rule) =>
        rule.GroupId is "app-shutdown" or "service-shutdown" ? 1 : 4;

    private static bool RestoresByRemovingOracle(LocalRule rule) =>
        rule.GroupId is "app-shutdown" or "gpu-tdr" or "fullscreen" ||
        rule.Name == "SvcHostSplitThresholdInKB";

    private static bool NeedsAdministratorOracle(string groupId)
    {
        foreach (LocalRule rule in Table)
            if (rule.GroupId == groupId && rule.Machine) return true;
        return false;
    }

    private static List<object> ValueShapes() => new()
    {
        null,
        "1", "5000", "2", "8", "20", "0", "-1", "2000", "1999", "2001", "4999", "6000",
        "", "   ", " 2 ", "+2", "02", "0x2", "2147483647", "2147483648", "-2147483648",
        "\u00a02", "-0", "true",
        (object)(-1), 0, 1, 2, 8, 20, 1999, 2000, 2001, 4999, 5000, 6000,
        int.MaxValue, int.MinValue,
        4294967295L, 0L, new byte[] { 0, 0, 0, 0 }, new[] { "1" }, Array.Empty<string>()
    };

    private static LocalRule FindRule(string name)
    {
        foreach (LocalRule rule in Table) if (rule.Name == name) return rule;
        throw new InvalidOperationException("Pravidlo není v tabulce oracle: " + name);
    }

    private static object Get(object target, string property) =>
        target.GetType().GetProperty(property,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(target);

    private static string KindLabel(int? kind) => kind switch
    {
        null => "absent",
        0 => "Unknown", 1 => "String", 2 => "ExpandString", 3 => "Binary",
        4 => "DWord", 5 => "QWord", 6 => "MultiString", 7 => "None",
        _ => kind.ToString()
    };

    private static string Describe(object raw) => raw switch
    {
        null => "<null>",
        string text => Show(text),
        int number => number.ToString(CultureInfo.InvariantCulture) + ":DWord?",
        long number => number.ToString(CultureInfo.InvariantCulture) + ":QWord",
        byte[] => "<byte[]>",
        string[] => "<string[]>",
        _ => "<" + raw.GetType().Name + ">"
    };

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

$source = $source.Replace('__DLL__', $dllPath)
Add-Type -Language CSharp -TypeDefinition $source | Out-Null

$result = [DefaultGuardProbe]::Run($coreDll)
Write-Host $result
if ($result -notmatch 'PARITY_OK') { throw 'Rozhodovací tabulka Default Guardu se nad maticí vstupů neshodla.' }
