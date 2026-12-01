param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 20000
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
        internal static int ProbeVersion = 0x000D5B00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public sealed record NetworkLatencyReport(
        string Target, int Sent, int Received,
        double MinMs, double AvgMs, double MaxMs,
        double JitterMs, double LossPercent);
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\RustNativeCore.NicAb.cs',
    'src\SpankyhoOptimizer\Services\NicAbEvaluationPolicy.cs'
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

public static class NicAbProbe
{
    private static int _comparisons;
    private static int _scenarios;
    private static int _boundaries;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_evaluate_nic_ab", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_evaluate(
        double baselineAvgMs, double baselineJitterMs, double baselineLossPercent,
        double trialAvgMs, double trialJitterMs, double trialLossPercent, IntPtr result);

    public static string Run(int randomScenarios)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.NicAbAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        Type nativeType = typeof(RustNativeCore).GetNestedType("NicAbEvaluationNative", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Native NIC A/B ABI type missing.");
        if (Marshal.SizeOf(nativeType) != 32)
            throw new InvalidOperationException($"Native NIC A/B ABI size is {Marshal.SizeOf(nativeType)}, expected 32.");
        RustNativeCore.ProbeVersion = abi;
        SetFallback(false);

        Boundaries();
        var random = new Random(0x4E4943);
        double[] pool = Pool();
        for (int scenario = 0; scenario < randomScenarios; scenario++)
        {
            NetworkLatencyReport baseline;
            NetworkLatencyReport trial;
            if ((scenario & 3) == 0)
            {
                baseline = Report(random.NextDouble() * 500.0, random.NextDouble() * 250.0, random.NextDouble() * 100.0);
                trial = Report(random.NextDouble() * 500.0, random.NextDouble() * 250.0, random.NextDouble() * 100.0);
            }
            else if ((scenario & 3) == 1)
            {
                baseline = Report(pool[random.Next(pool.Length)], pool[random.Next(pool.Length)], pool[random.Next(pool.Length)]);
                trial = Report(pool[random.Next(pool.Length)], pool[random.Next(pool.Length)], pool[random.Next(pool.Length)]);
            }
            else if ((scenario & 3) == 2)
            {
                baseline = Report(100.0, 10.0, 5.0);
                trial = Report(150.05, 0.0, 1.0);
            }
            else
            {
                baseline = Report(100.0, 10.0, 5.0);
                trial = Report(NextDown(150.05), 0.0, 1.0);
            }
            Check(baseline, trial);
        }

        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        SetFallback(false);
        return FormattableString.Invariant($"NIC_AB_NATIVE_OK abi=0x{abi:X8} scenarios={_scenarios} comparisons={_comparisons} diffs=0 boundaries={_boundaries} rawGuards={rawGuards} fallbacks={fallbacks}");
    }

    private static void Boundaries()
    {
        int start = _scenarios;
        Check(Report(100, 10, 5), Report(150.05, 0, 1));
        Check(Report(100, 10, 5), Report(NextDown(150.05), 0, 1));
        Check(Report(100, 10, 5), Report(100, 0, 5.0000001));
        Check(Report(100, 10, 5), Report(100, 0, 4.9999999));
        Check(Report(1, 0, 0), Report(0.4, 0, 0));
        Check(Report(100, 0, 0), Report(96.9, 0, 0));
        Check(Report(100, 0, 0), Report(97, 0, 0));
        Check(Report(double.NaN, 1, 0), Report(1, 1, 0));
        Check(Report(1, 1, 0), Report(double.NaN, 1, 0));
        Check(Report(double.PositiveInfinity, 0, 0), Report(1, 0, 0));
        Check(Report(double.NegativeInfinity, 0, 0), Report(1, 0, 0));
        Check(Report(double.NegativeInfinity, 0, 0), Report(double.NegativeInfinity, 0, 0));
        Check(Report(-0.0, -0.0, -0.0), Report(0.0, 0.0, 0.0));
        Check(Report(0.0, 0.0, 0.0), Report(-0.0, -0.0, -0.0));
        Check(Report(double.MaxValue, 0, 0), Report(0, 0, 0));
        Check(Report(-double.MaxValue, 0, 0), Report(-double.MaxValue, 0, 0));
        Check(Report(double.Epsilon, -double.Epsilon, 0), Report(0, 0, 0));
        Check(Report(BitConverter.Int64BitsToDouble(0x7FF8000000000001), 0, 0), Report(1, 0, 0));
        Check(Report(1, 0, 0), Report(BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000002)), 0, 0));
        Check(Report(double.MinValue, double.MaxValue, 100), Report(double.MaxValue, double.MinValue, 0));
        Check(Report(25, 2.5, 0), Report(20, 2, 0));
        _boundaries = _scenarios - start;
    }

    private static void Check(NetworkLatencyReport baseline, NetworkLatencyReport trial)
    {
        _scenarios++;
        NicAbEvaluation expected = Original(baseline, trial);
        Require(RustNativeCore.TryEvaluateNicAb(
            baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
            trial.AvgMs, trial.JitterMs, trial.LossPercent,
            out double baselineScore, out double trialScore, out double requiredGain,
            out bool improved), $"native wrapper fell back at scenario {_scenarios}");
        Compare(expected, new NicAbEvaluation(baselineScore, trialScore, requiredGain, improved),
            $"wrapper scenario={_scenarios}");
        Compare(expected, NicAbEvaluationPolicy.Evaluate(baseline, trial),
            $"policy scenario={_scenarios}");

        SetFallback(true);
        Compare(expected, NicAbEvaluationPolicy.Evaluate(baseline, trial),
            $"managed fallback scenario={_scenarios}");
        SetFallback(false);
    }

    private static NicAbEvaluation Original(NetworkLatencyReport baseline, NetworkLatencyReport trial)
    {
        double baselineScore = baseline.AvgMs + (baseline.JitterMs * 1.5) + (baseline.LossPercent * 10.0);
        double trialScore = trial.AvgMs + (trial.JitterMs * 1.5) + (trial.LossPercent * 10.0);
        double requiredGain = Math.Max(0.5, baselineScore * 0.03);
        bool improved =
            trial.LossPercent <= baseline.LossPercent &&
            trialScore + requiredGain < baselineScore;
        return new NicAbEvaluation(baselineScore, trialScore, requiredGain, improved);
    }

    private static int RawGuards()
    {
        var baseline = Report(100, 10, 5);
        var trial = Report(120, 5, 1);
        IntPtr output = Marshal.AllocHGlobal(32);
        try
        {
            int guards = 0;
            Require(raw_evaluate(baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
                trial.AvgMs, trial.JitterMs, trial.LossPercent, IntPtr.Zero) == -1, "null result");
            guards++;
            Require(raw_evaluate(baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
                trial.AvgMs, trial.JitterMs, trial.LossPercent, IntPtr.Add(output, 1)) == -1, "misaligned result");
            guards++;
            Require(raw_evaluate(baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
                trial.AvgMs, trial.JitterMs, trial.LossPercent, output) == 1, "valid result");
            guards++;
            NicAbEvaluation expected = Original(baseline, trial);
            Compare(expected, new NicAbEvaluation(
                ReadDouble(output, 0), ReadDouble(output, 1), ReadDouble(output, 2),
                Marshal.ReadInt32(output, 24) != 0), "raw result");
            return guards;
        }
        finally
        {
            Marshal.FreeHGlobal(output);
        }
    }

    private static int Fallbacks(int abi)
    {
        var baseline = Report(100, 10, 5);
        var trial = Report(120, 5, 1);
        NicAbEvaluation expected = Original(baseline, trial);
        int fallbacks = 0;
        RustNativeCore.ProbeVersion = RustNativeCore.NicAbAbi - 1;
        SetCache(-1);
        Require(!RustNativeCore.TryEvaluateNicAb(
            baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
            trial.AvgMs, trial.JitterMs, trial.LossPercent,
            out _, out _, out _, out _), "old ABI wrapper must fall back");
        Compare(expected, NicAbEvaluationPolicy.Evaluate(baseline, trial), "old ABI policy");
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        RustNativeCore.ProbeAvailable = false;
        Require(!RustNativeCore.TryEvaluateNicAb(
            baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
            trial.AvgMs, trial.JitterMs, trial.LossPercent,
            out _, out _, out _, out _), "unavailable core wrapper must fall back");
        Compare(expected, NicAbEvaluationPolicy.Evaluate(baseline, trial), "unavailable core policy");
        fallbacks++;

        RustNativeCore.ProbeAvailable = true;
        SetCache(0);
        Require(!RustNativeCore.TryEvaluateNicAb(
            baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
            trial.AvgMs, trial.JitterMs, trial.LossPercent,
            out _, out _, out _, out _), "disabled cache wrapper must fall back");
        Compare(expected, NicAbEvaluationPolicy.Evaluate(baseline, trial), "disabled cache policy");
        fallbacks++;
        SetFallback(false);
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
        0.125, 0.3, 1.0, 1.125, 16.666666666666668, 499.75
    };

    private static NetworkLatencyReport Report(double avgMs, double jitterMs, double lossPercent) =>
        new("probe", 10, 10, avgMs, avgMs, avgMs, jitterMs, lossPercent);

    private static double NextDown(double value) =>
        BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(value) - 1);

    private static double ReadDouble(IntPtr pointer, int index) =>
        BitConverter.Int64BitsToDouble(Marshal.ReadInt64(pointer, index * 8));

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_nicAbAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetCache(int value) => CacheField().SetValue(null, value);

    private static void SetFallback(bool fallback)
    {
        CacheField().SetValue(null, fallback ? 0 : (RustNativeCore.ProbeVersion >= RustNativeCore.NicAbAbi ? 1 : -1));
        RustNativeCore.ProbeAvailable = true;
    }

    private static void Compare(NicAbEvaluation expected, NicAbEvaluation actual, string label)
    {
        CompareDouble(expected.BaselineScore, actual.BaselineScore, $"{label} baseline");
        CompareDouble(expected.TrialScore, actual.TrialScore, $"{label} trial");
        CompareDouble(expected.RequiredGain, actual.RequiredGain, $"{label} required gain");
        _comparisons++;
        if (expected.Improved != actual.Improved)
            throw new InvalidOperationException($"NIC A/B mismatch at comparison {_comparisons} ({label} improved): managed={expected.Improved}, native={actual.Improved}.");
    }

    private static void CompareDouble(double expected, double actual, string label)
    {
        _comparisons++;
        bool equal = double.IsNaN(expected)
            ? double.IsNaN(actual)
            : BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual);
        if (!equal)
            throw new InvalidOperationException($"NIC A/B mismatch at comparison {_comparisons} ({label}): managed=[{expected:R}], native=[{actual:R}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"NIC A/B raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[NicAbProbe]::Run($Scenarios)
