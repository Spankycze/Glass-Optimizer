param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5400;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public sealed class AdaptivePowerRuntimeStatus
    {
        public DateTime UpdatedUtc { get; set; }
        public bool GameActive { get; set; }
        public bool RealIdle { get; set; }
        public double LoadPercent { get; set; }
    }

    public static class AdaptivePowerRuntimeService
    {
        [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_power_status_fresh", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_status_fresh(byte present, long updated, byte updatedKind,
            long now, byte nowKind, long maximumAge);

        public static bool IsStatusFresh(AdaptivePowerRuntimeStatus? status, DateTime nowUtc)
        {
            if (!RustNativeCore.IsAvailable) return false;
            DateTime updated = status?.UpdatedUtc ?? DateTime.MinValue;
            int result = raw_status_fresh((byte)(status is null ? 0 : 1), updated.Ticks,
                (byte)updated.Kind, nowUtc.Ticks, (byte)nowUtc.Kind,
                TimeSpan.FromSeconds(20).Ticks);
            if (result == -3)
                throw new ArgumentOutOfRangeException(nameof(nowUtc));
            return result == 1;
        }
    }

    public static class AiCpuLoadSelectionPolicy
    {
        [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_cpu_load_is_valid", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_cpu_load_is_valid(double value);

        public static bool IsValid(double value) =>
            RustNativeCore.IsAvailable && raw_cpu_load_is_valid(value) == 1;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AiMaintenanceTelemetryAgreementPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiMaintenanceTelemetryAgreement.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class AiMaintenanceTelemetryAgreementProbe
{
    private static int _comparisons;
    private static int _boundaries;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_maintenance_telemetry_agreement", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_agreement(byte present, byte cpuValid, byte statusFresh,
        byte nowKind, byte statusGameActive, byte statusRealIdle, byte gameActive,
        byte realIdle, byte updatedKind, double statusLoadPercent, double cpuPercent);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiMaintenanceTelemetryAgreementAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios();
        int boundaries = Boundaries();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        return FormattableString.Invariant($"AI_MAINTENANCE_TELEMETRY_AGREEMENT_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks}");
    }

    private static int WrapperScenarios()
    {
        byte[] flags = { 0, 1 };
        byte[] kinds = { 0, 1, 2 };
        double above = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(0.11) + 1);
        (double Status, double Cpu)[] pairs =
        {
            (double.NaN, 0), (0, double.NaN),
            (double.NegativeInfinity, 0), (0, double.PositiveInfinity),
            (-0.000_001, 0), (0, -0.000_001), (-0.05, 0),
            (0, 0), (0, 0.11), (0.11, 0), (0, above), (above, 0),
            (4.89, 5), (5, 4.89), (5, 5.11),
            (99.89, 100), (100, 99.89), (100.05, 100), (100, 100)
        };
        int scenarios = 0;
        foreach (byte present in flags)
        foreach (byte cpuValid in flags)
        foreach (byte fresh in flags)
        foreach (byte statusGame in flags)
        foreach (byte statusIdle in flags)
        foreach (byte game in flags)
        foreach (byte idle in flags)
        foreach (byte nowKind in kinds)
        foreach (byte updatedKind in kinds)
        foreach ((double statusLoad, double cpuLoad) in pairs)
        {
            bool expected = ManagedAgreement(present != 0, cpuValid != 0, fresh != 0,
                (DateTimeKind)nowKind, statusGame != 0, statusIdle != 0,
                game != 0, idle != 0, (DateTimeKind)updatedKind, statusLoad, cpuLoad);
            if (!RustNativeCore.TryAiMaintenanceTelemetryAgreement(
                    present != 0, cpuValid != 0, fresh != 0, (DateTimeKind)nowKind,
                    statusGame != 0, statusIdle != 0, game != 0, idle != 0,
                    (DateTimeKind)updatedKind, statusLoad, cpuLoad, out bool actual))
                throw new InvalidOperationException("Valid telemetry agreement input fell back to managed code.");
            Compare(expected, actual, $"wrapper p={present} c={cpuValid} f={fresh} sg={statusGame} si={statusIdle} g={game} i={idle} nk={nowKind} uk={updatedKind} sl={statusLoad} cl={cpuLoad}");
            scenarios++;
        }
        return scenarios;
    }

    private static int PolicyScenarios()
    {
        DateTime now = new(2026, 11, 24, 22, 0, 0, DateTimeKind.Utc);
        DateTime[] updatedValues =
        {
            now.AddSeconds(-21), now.AddSeconds(-20), now.AddSeconds(-1),
            now.AddSeconds(5), now.AddSeconds(5.0001), DateTime.MinValue,
            DateTime.SpecifyKind(now.AddSeconds(-1), DateTimeKind.Local),
            DateTime.SpecifyKind(now.AddSeconds(-1), DateTimeKind.Unspecified)
        };
        double[] statusLoads =
        {
            double.NaN, double.NegativeInfinity, -0.000_001, -0.05, 0,
            0.89, 1, 4.89, 5, 100, 100.05, double.PositiveInfinity
        };
        double[] cpuLoads =
        {
            double.NaN, double.NegativeInfinity, -0.000_001, 0, 0.89,
            1, 4.89, 5, 5.11, 100, 100.0001, double.PositiveInfinity
        };
        bool[] flags = { false, true };
        int scenarios = 0;
        foreach (DateTime updated in updatedValues)
        foreach (double statusLoad in statusLoads)
        foreach (bool statusIdle in flags)
        foreach (bool statusGame in flags)
        foreach (bool idle in flags)
        foreach (bool game in flags)
        foreach (double cpuLoad in cpuLoads)
        foreach (DateTimeKind nowKind in new[] { DateTimeKind.Unspecified, DateTimeKind.Utc, DateTimeKind.Local })
        {
            DateTime specifyUpdated = updated.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(updated, DateTimeKind.Unspecified)
                : updated;
            var status = new AdaptivePowerRuntimeStatus
            {
                UpdatedUtc = specifyUpdated,
                LoadPercent = statusLoad,
                RealIdle = statusIdle,
                GameActive = statusGame
            };
            DateTime current = DateTime.SpecifyKind(now, nowKind);
            Compare(
                AiMaintenanceTelemetryAgreementPolicy.ManagedMatches(status, cpuLoad, idle, game, current),
                WithNative(() => AiMaintenanceTelemetryAgreementPolicy.Matches(status, cpuLoad, idle, game, current)),
                $"policy updated={updated:O} sl={statusLoad} si={statusIdle} sg={statusGame} i={idle} g={game} cl={cpuLoad} nk={nowKind}");
            scenarios++;
        }

        foreach (double cpuLoad in cpuLoads)
        foreach (bool idle in flags)
        foreach (bool game in flags)
        foreach (DateTimeKind nowKind in new[] { DateTimeKind.Unspecified, DateTimeKind.Utc, DateTimeKind.Local })
        {
            DateTime current = DateTime.SpecifyKind(now, nowKind);
            Compare(
                AiMaintenanceTelemetryAgreementPolicy.ManagedMatches(null, cpuLoad, idle, game, current),
                WithNative(() => AiMaintenanceTelemetryAgreementPolicy.Matches(null, cpuLoad, idle, game, current)),
                $"policy null cl={cpuLoad} i={idle} g={game} nk={nowKind}");
            scenarios++;
        }
        DateTime maximumNow = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var maximumStatus = new AdaptivePowerRuntimeStatus
        {
            UpdatedUtc = maximumNow.AddSeconds(-1),
            LoadPercent = 1,
            RealIdle = true
        };
        Compare(
            AiMaintenanceTelemetryAgreementPolicy.ManagedMatches(maximumStatus, double.NaN, true, false, maximumNow),
            WithNative(() => AiMaintenanceTelemetryAgreementPolicy.Matches(maximumStatus, double.NaN, true, false, maximumNow)),
            "invalid CPU preserves freshness short-circuit at DateTime.MaxValue");
        scenarios++;
        return scenarios;
    }

    private static int Boundaries()
    {
        byte[] baseline = { 1, 1, 1, 1, 0, 1, 0, 1, 1 };
        Check(baseline, 0.11, 0, 1, "Exact rounding tolerance");
        Check(baseline, BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(0.11) + 1),
            0, 0, "Above rounding tolerance");

        byte[] gameMismatch = (byte[])baseline.Clone();
        gameMismatch[4] = 1;
        Check(gameMismatch, 1, 0, 0, "Game mismatch");
        byte[] idleMismatch = (byte[])baseline.Clone();
        idleMismatch[5] = 0;
        Check(idleMismatch, 1, 1, 0, "Idle mismatch");
        byte[] invalidCpu = (byte[])baseline.Clone();
        invalidCpu[1] = 0;
        Check(invalidCpu, 1, 1, 0, "Invalid CPU evidence");
        byte[] stale = (byte[])baseline.Clone();
        stale[2] = 0;
        Check(stale, 1, 1, 0, "Stale status");
        byte[] unspecifiedNow = (byte[])baseline.Clone();
        unspecifiedNow[3] = 0;
        Check(unspecifiedNow, 1, 1, 0, "Unspecified now");
        byte[] localUpdated = (byte[])baseline.Clone();
        localUpdated[8] = 2;
        Check(localUpdated, 1, 1, 0, "Local updated");
        Check(baseline, double.NaN, 1, 0, "NaN status load");
        Check(baseline, 1, double.PositiveInfinity, 0, "Infinite CPU load");
        byte[] missing = (byte[])baseline.Clone();
        missing[0] = 0;
        Check(missing, double.NaN, double.PositiveInfinity, 0, "Missing status");
        Check(baseline, 0, 0, 1, "Zero load");
        Check(baseline, -0.05, 0, 1, "Finite negative status delta");
        Check(baseline, 100.05, 100, 1, "Finite high status delta");
        return _boundaries;
    }

    private static void Check(byte[] flags, double statusLoad, double cpuLoad,
        int expected, string label)
    {
        _boundaries++;
        Compare(expected, Raw(flags, flags[3], flags[8], statusLoad, cpuLoad), label);
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (byte invalid in new byte[] { 2, 255 })
        {
            foreach (int index in new[] { 0, 1, 2, 4, 5, 6, 7 })
            {
                byte[] flags = { 1, 1, 1, 1, 0, 1, 0, 1, 1 };
                flags[index] = invalid;
                Require(Raw(flags, 1, 1, 0, 0) == -1, $"flag {index}");
                count++;
            }
        }
        foreach (byte invalid in new byte[] { 3, 255 })
        {
            byte[] flags = { 1, 1, 1, 1, 0, 1, 0, 1, 1 };
            Require(Raw(flags, invalid, 1, 0, 0) == -1, "now kind");
            Require(Raw(flags, 1, invalid, 0, 0) == -1, "updated kind");
            count += 2;
        }
        byte[] missing = { 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        Require(Raw(missing, 0, 0, double.NaN, double.PositiveInfinity) == 0,
            "missing status is a valid negative verdict");
        count++;
        return count;
    }

    private static int Raw(byte[] flags, byte nowKind, byte updatedKind,
        double statusLoad, double cpuLoad) =>
        raw_agreement(flags[0], flags[1], flags[2], nowKind, flags[4], flags[5],
            flags[6], flags[7], updatedKind, statusLoad, cpuLoad);

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try { ComparePolicyFallback(); count++; }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiMaintenanceTelemetryAgreementAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try { ComparePolicyFallback(); count++; }
        finally { RustNativeCore.ProbeVersion = abi; field.SetValue(null, original); }

        field.SetValue(null, 0);
        try { ComparePolicyFallback(); count++; }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static void ComparePolicyFallback()
    {
        DateTime now = new(2026, 11, 24, 22, 0, 0, DateTimeKind.Utc);
        var status = new AdaptivePowerRuntimeStatus
        {
            UpdatedUtc = now.AddSeconds(-1),
            LoadPercent = 1,
            RealIdle = true
        };
        Compare(AiMaintenanceTelemetryAgreementPolicy.ManagedMatches(status, 1, true, false, now),
            AiMaintenanceTelemetryAgreementPolicy.Matches(status, 1, true, false, now),
            "unavailable telemetry agreement fallback");
    }

    private static bool ManagedAgreement(bool present, bool cpuValid, bool fresh,
        DateTimeKind nowKind, bool statusGame, bool statusIdle, bool game, bool idle,
        DateTimeKind updatedKind, double statusLoad, double cpuLoad) =>
        present && cpuValid && fresh && nowKind == DateTimeKind.Utc &&
        updatedKind == DateTimeKind.Utc && double.IsFinite(statusLoad) &&
        double.IsFinite(cpuLoad) && Math.Abs(statusLoad - cpuLoad) <= 0.11 &&
        statusIdle == idle && statusGame == game;

    private static T WithNative<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = true;
        return policy();
    }

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Telemetry agreement mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Telemetry agreement raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiMaintenanceTelemetryAgreementProbe]::Run()
