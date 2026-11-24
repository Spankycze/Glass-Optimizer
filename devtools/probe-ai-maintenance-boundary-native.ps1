param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Rounds = 250000,
    [int]$Repeats = 5
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
namespace SpankyhoOptimizer.Services
{
    public static class LogService
    {
        public static void Info(string category, string message) { }
    }

    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5300;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public enum AiWorkloadClass
    {
        Unknown,
        Idle,
        Background,
        Interactive,
        Game
    }

    public sealed class AdaptivePowerRuntimeStatus
    {
        public DateTime UpdatedUtc { get; set; }
        public bool GameActive { get; set; }
        public bool RealIdle { get; set; }
        public double LoadPercent { get; set; }
        public string? Workload { get; set; }
    }

    public static class AdaptivePowerRuntimeService
    {
        public static bool IsStatusFresh(AdaptivePowerRuntimeStatus? status, DateTime nowUtc)
        {
            if (status is null || status.UpdatedUtc.Kind != DateTimeKind.Utc ||
                nowUtc.Kind != DateTimeKind.Utc || status.UpdatedUtc == DateTime.MinValue)
                return false;
            long difference = nowUtc.Ticks - status.UpdatedUtc.Ticks;
            return difference >= -TimeSpan.TicksPerSecond * 5 &&
                difference <= TimeSpan.TicksPerSecond * 20;
        }
    }

    public static class AiSharedWorkloadPolicy
    {
        public static AiWorkloadClass Resolve(
            AdaptivePowerRuntimeStatus? status, bool realIdle, double loadPercent, DateTime nowUtc)
        {
            if (status is null) return AiWorkloadClass.Unknown;
            if (status.GameActive) return AiWorkloadClass.Game;
            if (string.Equals(status.Workload, "Background", StringComparison.OrdinalIgnoreCase))
                return AiWorkloadClass.Background;
            if (string.Equals(status.Workload, "Interactive", StringComparison.OrdinalIgnoreCase))
                return AiWorkloadClass.Interactive;
            return realIdle && double.IsFinite(loadPercent) && loadPercent <= 3
                ? AiWorkloadClass.Idle
                : AiWorkloadClass.Unknown;
        }

        public static bool AllowsBackgroundAutomation(AiWorkloadClass workload) =>
            workload is AiWorkloadClass.Idle or AiWorkloadClass.Background;
    }

    public static class AiBackgroundPerformancePolicy
    {
        public const double MaximumQuietLoadPercent = 5.0;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AiMaintenanceBoundaryEvidencePolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiMaintenanceBoundary.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class AiMaintenanceBoundaryProbe
{
    private static int _comparisons;
    private static int _boundaries;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_maintenance_boundary", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_boundary(
        byte present, byte interruptedRecoveryPending, byte smoothnessStillSafe,
        byte statusFresh, byte nowKind, byte gameActive, byte realIdle,
        byte updatedKind, double loadPercent, int workload);

    public static string Run(int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiMaintenanceBoundaryAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios();
        int boundaries = Boundaries();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        var managedSamples = new List<(double Ms, long Bytes)>();
        var nativeSamples = new List<(double Ms, long Bytes)>();
        for (int repeat = 0; repeat < repeats; repeat++)
        {
            managedSamples.Add(Measure(rounds, false));
            nativeSamples.Add(Measure(rounds, true));
        }
        double managedMs = Median(managedSamples.Select(x => x.Ms));
        double nativeMs = Median(nativeSamples.Select(x => x.Ms));
        long managedBytes = (long)Median(managedSamples.Select(x => (double)x.Bytes));
        long nativeBytes = (long)Median(nativeSamples.Select(x => (double)x.Bytes));
        return FormattableString.Invariant($"AI_MAINTENANCE_BOUNDARY_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int WrapperScenarios()
    {
        byte[] flags = { 0, 1 };
        byte[] kinds = { 0, 1, 2 };
        double[] loads =
        {
            double.NaN, double.NegativeInfinity, -0.000_001, 0, 3, 5,
            5.000_000_000_001, 100, double.PositiveInfinity
        };
        int scenarios = 0;
        foreach (byte present in flags)
        foreach (byte interrupted in flags)
        foreach (byte smooth in flags)
        foreach (byte fresh in flags)
        foreach (byte game in flags)
        foreach (byte idle in flags)
        foreach (byte nowKind in kinds)
        foreach (byte updatedKind in kinds)
        foreach (double load in loads)
        for (int workload = 0; workload <= 4; workload++)
        {
            bool expected = ManagedBoundary(
                present != 0, interrupted != 0, smooth != 0, fresh != 0,
                (DateTimeKind)nowKind, game != 0, idle != 0,
                (DateTimeKind)updatedKind, load, workload);
            if (!RustNativeCore.TryAiMaintenanceBoundary(
                    present != 0, interrupted != 0, smooth != 0, fresh != 0,
                    (DateTimeKind)nowKind, game != 0, idle != 0,
                    (DateTimeKind)updatedKind, load, workload, out bool actual))
                throw new InvalidOperationException("Valid boundary input fell back to managed code.");
            Compare(expected, actual, $"wrapper p={present} i={interrupted} s={smooth} f={fresh} g={game} idle={idle} nk={nowKind} uk={updatedKind} load={load} w={workload}");
            scenarios++;
        }
        return scenarios;
    }

    private static int PolicyScenarios()
    {
        DateTime now = new(2026, 11, 24, 22, 0, 0, DateTimeKind.Utc);
        var statuses = new List<AdaptivePowerRuntimeStatus?>
        {
            null,
            Status(now.AddSeconds(-1), 1, true, null),
            Status(now.AddSeconds(-1), 5, true, null),
            Status(now.AddSeconds(-1), 5.000_000_000_001, true, null),
            Status(now.AddSeconds(-1), 4.5, true, "Background"),
            Status(now.AddSeconds(-1), 1, true, "Interactive"),
            Status(now.AddSeconds(-1), 1, true, null, true),
            Status(now.AddSeconds(-21), 1, true, null),
            Status(now.AddSeconds(6), 1, true, null),
            Status(now.AddSeconds(-1), double.NaN, true, null),
            Status(new DateTime(now.Ticks, DateTimeKind.Local), 1, true, null),
            Status(now.AddSeconds(-1), 1, false, null)
        };
        int scenarios = 0;
        foreach (AdaptivePowerRuntimeStatus? status in statuses)
        foreach (DateTimeKind nowKind in new[] { DateTimeKind.Unspecified, DateTimeKind.Utc, DateTimeKind.Local })
        foreach (byte smooth in new byte[] { 0, 1 })
        foreach (byte interrupted in new byte[] { 0, 1 })
        {
            DateTime current = nowKind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(now, DateTimeKind.Unspecified)
                : DateTime.SpecifyKind(now, nowKind);
            Compare(
                AiMaintenanceBoundaryEvidencePolicy.ManagedCanStartNewTrial(
                    status, current, smooth != 0, interrupted != 0),
                WithNative(() => AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(
                    status, current, smooth != 0, interrupted != 0)),
                $"policy status={status?.UpdatedUtc:O} load={status?.LoadPercent} nowKind={nowKind} smooth={smooth} interrupted={interrupted}");
            scenarios++;
        }
        return scenarios;
    }

    private static AdaptivePowerRuntimeStatus Status(
        DateTime updated, double load, bool realIdle, string? workload, bool game = false) =>
        new()
        {
            UpdatedUtc = updated,
            LoadPercent = load,
            RealIdle = realIdle,
            Workload = workload,
            GameActive = game
        };

    private static int Boundaries()
    {
        Check(1, 0, 1, 1, 1, 0, 1, 1, 5, 1, 1, "Exact quiet limit");
        Check(1, 0, 1, 1, 1, 0, 1, 1, 5.000_000_000_001, 1, 0, "Above quiet limit");
        Check(1, 0, 1, 1, 1, 0, 1, 1, double.NaN, 1, 0, "NaN load");
        Check(0, 0, 1, 1, 1, 0, 1, 1, 1, 1, 0, "Missing status");
        Check(1, 0, 1, 0, 1, 0, 1, 1, 1, 1, 0, "Stale status");
        Check(1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 0, "Game active");
        Check(1, 1, 1, 1, 1, 0, 1, 1, 1, 1, 0, "Interrupted recovery");
        Check(1, 0, 0, 1, 1, 0, 1, 1, 1, 1, 0, "Unsafe smoothness");
        Check(1, 0, 1, 1, 0, 0, 1, 1, 1, 1, 0, "Unspecified now");
        Check(1, 0, 1, 1, 1, 0, 1, 2, 1, 1, 0, "Local updated");
        Check(1, 0, 1, 1, 1, 0, 1, 1, 5, 2, 1, "Background exact limit");
        Check(1, 0, 1, 1, 1, 0, 1, 1, 1, 3, 0, "Interactive denied");
        Check(1, 0, 1, 1, 1, 0, 1, 1, 0, 1, 1, "Zero load");
        return _boundaries;
    }

    private static void Check(
        byte present, byte interrupted, byte smooth, byte fresh, byte nowKind,
        byte game, byte idle, byte updatedKind, double load, int workload,
        int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_boundary(present, interrupted, smooth, fresh,
            nowKind, game, idle, updatedKind, load, workload), label);
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (byte invalid in new byte[] { 2, 255 })
        {
            Require(raw_boundary(invalid, 0, 1, 1, 1, 0, 1, 1, 1, 1) == -1, "present flag");
            Require(raw_boundary(1, invalid, 1, 1, 1, 0, 1, 1, 1, 1) == -1, "interrupted flag");
            Require(raw_boundary(1, 0, invalid, 1, 1, 0, 1, 1, 1, 1) == -1, "smooth flag");
            Require(raw_boundary(1, 0, 1, invalid, 1, 0, 1, 1, 1, 1) == -1, "fresh flag");
            Require(raw_boundary(1, 0, 1, 1, 1, invalid, 1, 1, 1, 1) == -1, "game flag");
            Require(raw_boundary(1, 0, 1, 1, 1, 0, invalid, 1, 1, 1) == -1, "idle flag");
            count += 6;
        }
        foreach (byte invalid in new byte[] { 3, 255 })
        {
            Require(raw_boundary(1, 0, 1, 1, invalid, 0, 1, 1, 1, 1) == -1, "now kind");
            Require(raw_boundary(1, 0, 1, 1, 1, 0, 1, invalid, 1, 1) == -1, "updated kind");
            count += 2;
        }
        foreach (int invalid in new[] { -1, 5, int.MaxValue })
        {
            Require(raw_boundary(1, 0, 1, 1, 1, 0, 1, 1, 1, invalid) == -1, "workload");
            count++;
        }
        Require(raw_boundary(0, 0, 1, 1, 1, 0, 1, 1, 1, int.MaxValue) == 0, "missing status short-circuit");
        count++;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try { ComparePolicyFallback(); count++; }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiMaintenanceBoundaryAbi",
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
        AdaptivePowerRuntimeStatus status = Status(now.AddSeconds(-1), 1, true, null);
        Compare(AiMaintenanceBoundaryEvidencePolicy.ManagedCanStartNewTrial(status, now, true, false),
            AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(status, now, true, false),
            "unavailable boundary fallback");
    }

    private static bool ManagedBoundary(
        bool present, bool interrupted, bool smooth, bool fresh, DateTimeKind nowKind,
        bool game, bool idle, DateTimeKind updatedKind, double load, int workload) =>
        present && !interrupted && smooth && fresh && nowKind == DateTimeKind.Utc &&
        !game && idle && updatedKind == DateTimeKind.Utc && double.IsFinite(load) &&
        load >= 0 && load <= 5 && workload is 1 or 2;

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            bool interrupted = (i & 1) != 0;
            bool smooth = (i & 2) != 0;
            bool fresh = (i & 4) != 0;
            bool game = (i & 8) != 0;
            bool idle = (i & 16) != 0;
            double load = (i % 11) / 2.0;
            int workload = i % 5;
            bool result;
            if (native)
            {
                if (!RustNativeCore.TryAiMaintenanceBoundary(
                        true, interrupted, smooth, fresh, DateTimeKind.Utc,
                        game, idle, DateTimeKind.Utc, load, workload, out result))
                    throw new InvalidOperationException("Benchmark native call fell back.");
            }
            else
            {
                result = ManagedBoundary(true, interrupted, smooth, fresh,
                    DateTimeKind.Utc, game, idle, DateTimeKind.Utc, load, workload);
            }
            _sink ^= result ? 1 : 0;
        }
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static T WithNative<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = true;
        return policy();
    }

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Maintenance boundary mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Maintenance boundary raw guard failed: {label}.");
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        int middle = sorted.Length / 2;
        return (sorted.Length & 1) == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiMaintenanceBoundaryProbe]::Run($Rounds, $Repeats)
