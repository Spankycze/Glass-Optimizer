param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 50000
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
namespace SpankyhoOptimizer.Services
{
    using System;
    using System.Runtime.InteropServices;

    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal const int Batch3Abi = 0x000D0B00;
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5D00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;

        [DllImport(DllName, EntryPoint = "spanky_ai_logical_core_is_sustained", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_logical_core_is_sustained(int streak);

        internal static bool TryAiLogicalCoreIsSustained(int streak, out bool sustained)
        {
            sustained = false;
            if (!IsAvailable || Version < Batch3Abi) return false;
            try
            {
                int result = raw_logical_core_is_sustained(streak);
                if (result is < 0 or > 1) return false;
                sustained = result == 1;
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { _available = false; return false; }
            catch (BadImageFormatException) { _available = false; return false; }
        }

        internal static bool TryAiLogicalCoreNextStreak(int previous, double? peakPercent, double overallCpuPercent, out int streak)
        {
            streak = 0;
            return false;
        }

        internal static bool TryAiLogicalCoreCanRetryProvider(DateTime failedUtc, DateTime nowUtc, out bool canRetry)
        {
            canRetry = false;
            return false;
        }
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiSmoothness.cs',
    'src\SpankyhoOptimizer\Services\AiLogicalCorePressurePolicy.cs',
    'src\SpankyhoOptimizer\Services\AiSmoothnessPressurePolicy.cs',
    'src\SpankyhoOptimizer\Services\AiSmoothnessRecoveryPolicy.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class AiSmoothnessProbe
{
    private static int _comparisons;
    private static int _scenarios;
    private static int _boundaries;
    private static int _recoveryComparisons;
    private static int _recoveryScenarios;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_smoothness_evaluate", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_evaluate(
        double usedRamPercent, double freeGib, double cpu, byte game,
        byte diskBusyPresent, double diskBusy, int sustainedDiskBusySamples,
        byte diskLatencyPresent, double diskLatencyMs, int sustainedDiskLatencySamples,
        int sustainedLogicalCoreSamples);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_smoothness_disk_latency_pressure", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_disk_latency_pressure(
        byte game, byte busyPresent, double busy, byte latencyPresent, double latencyMs);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_smoothness_sample_gap_reset_required", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_sample_gap_reset_required(long gapTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_smoothness_recovery_allows_experiment", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_recovery_allows_experiment(
        int quietSamples, long lastPressureTicks, long nowTicks, long cooldownTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_smoothness_recovery_remaining_seconds", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_recovery_remaining_seconds(
        int quietSamples, long lastPressureTicks, long nowTicks, long cooldownTicks);

    public static string Run(int randomScenarios)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiSmoothnessAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);

        Boundaries();
        RecoveryScenarios();
        var random = new Random(0x534D4F54);
        double[] pool = Pool();
        for (int scenario = 0; scenario < randomScenarios; scenario++)
        {
            double used;
            double free;
            double cpu;
            double? busy;
            double? latency;
            if ((scenario & 3) == 0)
            {
                used = random.NextDouble() * 105.0;
                free = random.NextDouble() * 64.0;
                cpu = random.NextDouble() * 105.0;
                busy = random.Next(5) == 0 ? null : random.NextDouble() * 110.0 - 5.0;
                latency = random.Next(5) == 0 ? null : random.NextDouble() * 5500.0;
            }
            else
            {
                used = pool[random.Next(pool.Length)];
                free = pool[random.Next(pool.Length)];
                cpu = pool[random.Next(pool.Length)];
                busy = random.Next(4) == 0 ? null : pool[random.Next(pool.Length)];
                latency = random.Next(4) == 0 ? null : pool[random.Next(pool.Length)];
            }
            int busySamples = random.Next(-1, 6);
            int latencySamples = random.Next(-1, 6);
            int coreSamples = random.Next(-1, 6);
            if ((scenario & 255) == 0) coreSamples = int.MaxValue;
            if ((scenario & 255) == 1) coreSamples = int.MinValue;
            Check(new Input(used, free, cpu, random.Next(2) == 1, busy, busySamples,
                latency, latencySamples, coreSamples));
        }

        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        SetCache(-1);
        RustNativeCore.ProbeVersion = abi;
        RustNativeCore.ProbeAvailable = true;
        return FormattableString.Invariant($"AI_SMOOTHNESS_NATIVE_OK abi=0x{abi:X8} scenarios={_scenarios} comparisons={_comparisons} diffs=0 boundaries={_boundaries} rawGuards={rawGuards} fallbacks={fallbacks} recoveryScenarios={_recoveryScenarios} recoveryComparisons={_recoveryComparisons}");
    }

    private static void RecoveryScenarios()
    {
        TimeSpan[] gaps =
        {
            TimeSpan.MinValue, TimeSpan.FromTicks(-1), TimeSpan.Zero, TimeSpan.FromTicks(1),
            TimeSpan.FromSeconds(75) - TimeSpan.FromTicks(1), TimeSpan.FromSeconds(75),
            TimeSpan.FromSeconds(75) + TimeSpan.FromTicks(1), TimeSpan.MaxValue
        };
        foreach (TimeSpan gap in gaps)
            CheckGap(gap);

        int[] quietSamples = { int.MinValue, -1, 0, 2, 3, 4, int.MaxValue };
        DateTime anchor = new(2026, 11, 25, 2, 0, 0, DateTimeKind.Utc);
        DateTime[] dates =
        {
            DateTime.MinValue, anchor, anchor.AddTicks(1), anchor.AddMinutes(2),
            anchor.AddMinutes(3), DateTime.MaxValue
        };
        TimeSpan[] cooldowns =
        {
            TimeSpan.FromSeconds(int.MinValue), TimeSpan.FromTicks(-1), TimeSpan.Zero,
            TimeSpan.FromTicks(1), TimeSpan.FromSeconds(120), TimeSpan.FromDays(1),
            TimeSpan.FromSeconds(int.MaxValue)
        };
        foreach (int quiet in quietSamples)
        foreach (DateTime last in dates)
        foreach (DateTime now in dates)
        foreach (TimeSpan cooldown in cooldowns)
            CheckRecovery(quiet, last, now, cooldown);

        var random = new Random(0x5245434F);
        for (int scenario = 0; scenario < 20000; scenario++)
        {
            int quiet = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
            DateTime last = new(random.NextInt64(0, DateTime.MaxValue.Ticks + 1), DateTimeKind.Utc);
            DateTime now = new(random.NextInt64(0, DateTime.MaxValue.Ticks + 1), DateTimeKind.Utc);
            TimeSpan cooldown = TimeSpan.FromTicks(random.NextInt64(-3_000_000_000_000_000L, 3_000_000_000_000_001L));
            CheckRecovery(quiet, last, now, cooldown);
        }

        Require(raw_recovery_allows_experiment(3, long.MinValue, long.MaxValue, 0) == -1,
            "raw recovery overflow must fall back");
        Require(raw_recovery_remaining_seconds(3, long.MinValue, long.MaxValue, 0) == -1,
            "raw remaining overflow must fall back");
    }

    private static void CheckGap(TimeSpan gap)
    {
        _recoveryScenarios++;
        bool expected = gap < TimeSpan.Zero || gap > TimeSpan.FromSeconds(75);
        int raw = raw_sample_gap_reset_required(gap.Ticks);
        Require(raw is 0 or 1, "raw sample gap verdict");
        CompareRecovery(expected, raw == 1, "raw sample gap");
        Require(RustNativeCore.TryAiSmoothnessSampleGapResetRequired(gap, out bool wrapped),
            "sample gap wrapper fell back");
        CompareRecovery(expected, wrapped, "sample gap wrapper");
        CompareRecovery(expected, AiSmoothnessRecoveryPolicy.IsSampleGapResetRequired(gap),
            "sample gap policy");
        SetCache(0);
        CompareRecovery(expected, AiSmoothnessRecoveryPolicy.IsSampleGapResetRequired(gap),
            "sample gap fallback");
        SetCache(-1);
    }

    private static void CheckRecovery(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown)
    {
        _recoveryScenarios++;
        bool expectedAllowed = OriginalAllowsExperiment(quietSamples, lastPressure, now, cooldown);
        int expectedRemaining = OriginalRemainingSeconds(quietSamples, lastPressure, now, cooldown);
        int rawAllowed = raw_recovery_allows_experiment(
            quietSamples, lastPressure.Ticks, now.Ticks, cooldown.Ticks);
        int rawRemaining = raw_recovery_remaining_seconds(
            quietSamples, lastPressure.Ticks, now.Ticks, cooldown.Ticks);
        Require(rawAllowed is 0 or 1, "raw recovery verdict");
        Require(rawRemaining >= 0, "raw recovery remaining");
        CompareRecovery(expectedAllowed, rawAllowed == 1, "raw recovery verdict");
        CompareRecovery(expectedRemaining, rawRemaining, "raw recovery remaining");
        Require(RustNativeCore.TryAiSmoothnessRecoveryAllowsExperiment(
                quietSamples, lastPressure, now, cooldown, out bool wrappedAllowed),
            "recovery wrapper fell back");
        Require(RustNativeCore.TryAiSmoothnessRecoveryRemainingSeconds(
                quietSamples, lastPressure, now, cooldown, out int wrappedRemaining),
            "recovery remaining wrapper fell back");
        CompareRecovery(expectedAllowed, wrappedAllowed, "recovery wrapper verdict");
        CompareRecovery(expectedRemaining, wrappedRemaining, "recovery wrapper remaining");
        CompareRecovery(expectedAllowed, AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            quietSamples, lastPressure, now, cooldown), "recovery policy verdict");
        CompareRecovery(expectedRemaining, AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            quietSamples, lastPressure, now, cooldown), "recovery policy remaining");
        SetCache(0);
        CompareRecovery(expectedAllowed, AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            quietSamples, lastPressure, now, cooldown), "recovery fallback verdict");
        CompareRecovery(expectedRemaining, AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            quietSamples, lastPressure, now, cooldown), "recovery fallback remaining");
        SetCache(-1);
    }

    private static bool OriginalAllowsExperiment(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown) =>
        quietSamples >= 3 && now >= lastPressure &&
        (lastPressure == DateTime.MinValue || now - lastPressure >= cooldown);

    private static int OriginalRemainingSeconds(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown)
    {
        if (quietSamples < 3) return 90;
        if (lastPressure == DateTime.MinValue) return 0;
        return Math.Max(0, (int)Math.Ceiling((cooldown - (now - lastPressure)).TotalSeconds));
    }

    private static void Boundaries()
    {
        int start = _scenarios;
        double[] used = { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1.0, -0.0, 0.0, 91.99999999999999, 92.0, 92.00000000000001, 99.99999999999999, 100.0, 100.00000000000001 };
        double[] free = { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1.0, -0.0, 0.0, 1.4999999999999998, 1.5, 1.5000000000000002, 3.9999999999999996, 4.0, 4.000000000000001 };
        double[] cpu = { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1.0, -0.0, 0.0, 74.99999999999999, 75.0, 75.00000000000001, 99.99999999999999, 100.0, 100.00000000000001 };
        foreach (double u in used)
        foreach (double f in free)
        foreach (double c in cpu)
        foreach (bool game in new[] { false, true })
        foreach (int coreSamples in new[] { 2, 3, int.MaxValue, int.MinValue })
            Check(new Input(u, f, c, game, null, 0, null, 0, coreSamples));

        double?[] busyValues = { null, double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1.0, -0.0, 0.0, 4.999999999999999, 5.0, 5.000000000000001, 79.99999999999999, 80.0, 80.00000000000001, 99.99999999999999, 100.0, 100.00000000000001 };
        double?[] latencyValues = { null, double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1.0, -0.0, 0.0, 49.99999999999999, 50.0, 50.00000000000001, 4999.999999999999, 5000.0, 5000.000000000001 };
        foreach (double? busy in busyValues)
        foreach (double? latency in latencyValues)
        foreach (int busySamples in new[] { 2, 3, int.MaxValue, int.MinValue })
        foreach (int latencySamples in new[] { 2, 3, int.MaxValue, int.MinValue })
        foreach (bool game in new[] { false, true })
        foreach (int coreSamples in new[] { 2, 3 })
            Check(new Input(40.0, 10.0, 15.0, game, busy, busySamples,
                latency, latencySamples, coreSamples));

        Check(new Input(BitConverter.Int64BitsToDouble(0x7FF8000000000001), 10, 15, false, null, 0, null, 0, 0));
        Check(new Input(40, 10, 15, false, BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000002)), 3, 85, 3, 0));
        _boundaries = _scenarios - start;
    }

    private static void Check(Input input)
    {
        _scenarios++;
        bool logicalSustained = AiLogicalCorePressurePolicy.IsSustained(input.CoreSamples);
        int expected = Original(input, logicalSustained);
        bool expectedDisk = OriginalDiskLatency(input);

        Require(RustNativeCore.TryAiSmoothnessEvaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples, out int state),
            $"native evaluate wrapper fell back at scenario {_scenarios}");
        CompareCode(expected, state, $"native evaluate scenario={_scenarios}");
        CompareState(expected, AiSmoothnessPressurePolicy.Evaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples),
            $"native policy scenario={_scenarios}");

        Require(RustNativeCore.TryAiSmoothnessDiskLatencyPressure(
            input.Busy, input.Latency, input.Game, out bool diskPressure),
            $"native disk wrapper fell back at scenario {_scenarios}");
        CompareDisk(expectedDisk, diskPressure, $"native disk wrapper scenario={_scenarios}");
        CompareDisk(expectedDisk, AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(
            input.Busy, input.Latency, input.Game), $"native disk policy scenario={_scenarios}");

        SetCache(0);
        CompareState(expected, AiSmoothnessPressurePolicy.Evaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples),
            $"disabled-cache policy scenario={_scenarios}");
        CompareDisk(expectedDisk, AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(
            input.Busy, input.Latency, input.Game), $"disabled-cache disk scenario={_scenarios}");

        SetCache(-1);
    }

    private static int Original(Input input, bool logicalSustained)
    {
        if (!double.IsFinite(input.Used) || !double.IsFinite(input.Free) ||
            !double.IsFinite(input.Cpu) || input.Used < 0 || input.Used > 100 ||
            input.Free < 0 || input.Cpu < 0 || input.Cpu > 100)
            return 0;
        if (input.Free < 1.5 || (input.Used >= 92 && input.Free < 4))
            return 1;
        if (input.Cpu >= 75)
            return 2;
        if (logicalSustained)
            return 3;
        if (input.Game)
            return 4;
        if (input.Busy is >= 80 and <= 100 && input.BusySamples >= 3)
            return 5;
        if (OriginalDiskLatency(input) && input.LatencySamples >= 3)
            return 6;
        return 7;
    }

    private static bool OriginalDiskLatency(Input input) =>
        !input.Game && input.Busy is >= 5 and <= 100 &&
        input.Latency is >= 50 and <= 5000 &&
        double.IsFinite(input.Busy.Value) && double.IsFinite(input.Latency.Value);

    private static int RawGuards()
    {
        int guards = 0;
        Require(raw_evaluate(40, 10, 15, 0, 1, 95, 3, 1, 85, 3, 0) == 5, "valid disk pressure");
        guards++;
        Require(raw_evaluate(40, 10, 15, 0, 1, 10, 0, 1, 85, 3, 0) == 6, "valid disk latency");
        guards++;
        Require(raw_evaluate(double.NaN, 10, 15, 0, 0, 0, 0, 0, 0, 0, 0) == 0, "invalid telemetry is Unknown");
        guards++;
        Require(raw_evaluate(40, 10, 15, 2, 0, 0, 0, 0, 0, 0, 0) == -1, "invalid game flag");
        guards++;
        Require(raw_evaluate(40, 10, 15, 0, 2, 0, 0, 0, 0, 0, 0) == -1, "invalid busy presence");
        guards++;
        Require(raw_evaluate(40, 10, 15, 0, 0, 0, 0, 2, 0, 0, 0) == -1, "invalid latency presence");
        guards++;
        Require(raw_disk_latency_pressure(2, 1, 10, 1, 85) == -1, "invalid disk game flag");
        guards++;
        Require(raw_disk_latency_pressure(0, 2, 10, 1, 85) == -1, "invalid disk busy presence");
        guards++;
        Require(raw_disk_latency_pressure(0, 1, 10, 2, 85) == -1, "invalid disk latency presence");
        guards++;
        Require(raw_disk_latency_pressure(0, 1, 10, 1, 85) == 1, "valid disk pressure predicate");
        guards++;
        return guards;
    }

    private static int Fallbacks(int abi)
    {
        var input = new Input(40.0, 10.0, 15.0, false, 95.0, 3, 85.0, 3, 3);
        int expected = Original(input, true);
        bool expectedDisk = OriginalDiskLatency(input);
        DateTime recoveryLast = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);
        DateTime recoveryNow = recoveryLast.AddMinutes(3);
        TimeSpan recoveryCooldown = TimeSpan.FromMinutes(2);
        bool expectedRecoveryAllowed = OriginalAllowsExperiment(3, recoveryLast, recoveryNow, recoveryCooldown);
        int expectedRecoveryRemaining = OriginalRemainingSeconds(3, recoveryLast, recoveryNow, recoveryCooldown);
        int fallbacks = 0;

        RustNativeCore.ProbeVersion = RustNativeCore.AiSmoothnessAbi - 1;
        SetCache(-1);
        Require(!RustNativeCore.TryAiSmoothnessEvaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples, out _), "old ABI evaluate wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessDiskLatencyPressure(
            input.Busy, input.Latency, input.Game, out _), "old ABI disk wrapper must fall back");
        CompareState(expected, AiSmoothnessPressurePolicy.Evaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples), "old ABI policy");
        CompareDisk(expectedDisk, AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(
            input.Busy, input.Latency, input.Game), "old ABI disk policy");
        Require(!RustNativeCore.TryAiSmoothnessSampleGapResetRequired(
            TimeSpan.FromSeconds(76), out _), "old ABI gap wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "old ABI recovery wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "old ABI remaining wrapper must fall back");
        CompareRecovery(expectedRecoveryAllowed, AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown), "old ABI recovery policy");
        CompareRecovery(expectedRecoveryRemaining, AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown), "old ABI remaining policy");
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        RustNativeCore.ProbeAvailable = false;
        Require(!RustNativeCore.TryAiSmoothnessEvaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples, out _), "unavailable core evaluate wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessDiskLatencyPressure(
            input.Busy, input.Latency, input.Game, out _), "unavailable core disk wrapper must fall back");
        CompareState(Original(input, false), AiSmoothnessPressurePolicy.Evaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples), "unavailable core policy");
        CompareDisk(expectedDisk, AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(
            input.Busy, input.Latency, input.Game), "unavailable core disk policy");
        Require(!RustNativeCore.TryAiSmoothnessSampleGapResetRequired(
            TimeSpan.FromSeconds(76), out _), "unavailable core gap wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "unavailable core recovery wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "unavailable core remaining wrapper must fall back");
        CompareRecovery(expectedRecoveryAllowed, AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown), "unavailable core recovery policy");
        CompareRecovery(expectedRecoveryRemaining, AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown), "unavailable core remaining policy");
        fallbacks++;

        RustNativeCore.ProbeAvailable = true;
        SetCache(0);
        Require(!RustNativeCore.TryAiSmoothnessEvaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples, out _), "disabled cache evaluate wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessDiskLatencyPressure(
            input.Busy, input.Latency, input.Game, out _), "disabled cache disk wrapper must fall back");
        CompareState(expected, AiSmoothnessPressurePolicy.Evaluate(
            input.Used, input.Free, input.Cpu, input.Game, input.Busy, input.BusySamples,
            input.Latency, input.LatencySamples, input.CoreSamples), "disabled cache policy");
        CompareDisk(expectedDisk, AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(
            input.Busy, input.Latency, input.Game), "disabled cache disk policy");
        Require(!RustNativeCore.TryAiSmoothnessSampleGapResetRequired(
            TimeSpan.FromSeconds(76), out _), "disabled cache gap wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "disabled cache recovery wrapper must fall back");
        Require(!RustNativeCore.TryAiSmoothnessRecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown, out _), "disabled cache remaining wrapper must fall back");
        CompareRecovery(expectedRecoveryAllowed, AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            3, recoveryLast, recoveryNow, recoveryCooldown), "disabled cache recovery policy");
        CompareRecovery(expectedRecoveryRemaining, AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            3, recoveryLast, recoveryNow, recoveryCooldown), "disabled cache remaining policy");
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        return fallbacks;
    }

    private static double[] Pool() => new[]
    {
        double.NaN,
        BitConverter.Int64BitsToDouble(0x7FF8000000000001),
        BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000002)),
        double.NegativeInfinity, double.PositiveInfinity,
        double.MinValue, double.MaxValue,
        -1000.0, -1.0, -double.Epsilon, -0.0, 0.0, double.Epsilon,
        0.125, 1.4999999999999998, 1.5, 3.9999999999999996, 4.0,
        49.99999999999999, 50.0, 74.99999999999999, 75.0,
        79.99999999999999, 80.0, 91.99999999999999, 92.0,
        99.99999999999999, 100.0, 4999.999999999999, 5000.0
    };

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_aiSmoothnessAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetCache(int value) => CacheField().SetValue(null, value);

    private static void CompareRecovery(bool expected, bool actual, string label)
    {
        _recoveryComparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"AI recovery mismatch at comparison {_recoveryComparisons} ({label}): managed={expected}, native={actual}.");
    }

    private static void CompareRecovery(int expected, int actual, string label)
    {
        _recoveryComparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"AI recovery mismatch at comparison {_recoveryComparisons} ({label}): managed={expected}, native={actual}.");
    }

    private static void CompareCode(int expected, int actual, string label)
    {
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"AI smoothness mismatch at comparison {_comparisons} ({label}): managed={expected}, native={actual}.");
    }

    private static void CompareState(int expected, string actual, string label)
    {
        _comparisons++;
        if (StateName(expected) != actual)
            throw new InvalidOperationException($"AI smoothness mismatch at comparison {_comparisons} ({label}): managed={StateName(expected)}, native={actual}.");
    }

    private static void CompareDisk(bool expected, bool actual, string label)
    {
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"AI smoothness disk mismatch at comparison {_comparisons} ({label}): managed={expected}, native={actual}.");
    }

    private static string StateName(int state) => state switch
    {
        0 => "Unknown",
        1 => "Memory pressure",
        2 => "CPU pressure",
        3 => "Single-core pressure",
        4 => "Gaming",
        5 => "Disk pressure",
        6 => "Disk latency",
        7 => "Normal",
        _ => throw new InvalidOperationException($"Unexpected state code {state}.")
    };

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"AI smoothness raw guard failed: {label}.");
    }

    private readonly record struct Input(
        double Used, double Free, double Cpu, bool Game,
        double? Busy, int BusySamples, double? Latency, int LatencySamples, int CoreSamples);
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiSmoothnessProbe]::Run($Scenarios)
