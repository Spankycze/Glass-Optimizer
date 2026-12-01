param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 12000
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
        internal static int ProbeVersion = 0x000D5A00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\RustNativeCore.NetworkLatency.cs',
    'src\SpankyhoOptimizer\Services\NetworkLatencySummaryPolicy.cs'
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

public static class NetworkLatencyProbe
{
    private const int MaximumSamples = 64;
    private static int _comparisons;
    private static int _scenarios;
    private static int _boundaries;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSummary
    {
        internal double MinMs;
        internal double AvgMs;
        internal double MaxMs;
        internal double JitterMs;
        internal double LossPercent;
    }

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_network_latency_summary", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_summary(IntPtr values, uint count, int sent, IntPtr result);

    public static string Run(int randomScenarios)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.NetworkLatencyAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        Type nativeType = typeof(RustNativeCore).GetNestedType("NetworkLatencySummaryNative", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Native summary ABI type missing.");
        if (Marshal.SizeOf(nativeType) != 40)
            throw new InvalidOperationException($"Native summary ABI size is {Marshal.SizeOf(nativeType)}, expected 40.");
        RustNativeCore.ProbeVersion = abi;
        SetFallback(false);

        Boundaries();
        var random = new Random(0x4E4554);
        double[] pool = Pool();
        for (int scenario = 0; scenario < randomScenarios; scenario++)
        {
            var values = new double[MaximumSamples];
            for (int i = 0; i < values.Length; i++)
                values[i] = pool[random.Next(pool.Length)];
            int count = random.Next(0, MaximumSamples + 1);
            int sent = random.Next(count, MaximumSamples + 1);
            if (sent == 0)
                sent = 1;
            if ((scenario & 255) == 0)
                sent = int.MaxValue;
            Check(values, count, sent);
        }

        int rawGuards = RawGuards();
        int wrapperGuards = WrapperGuards();
        int fallbacks = Fallbacks(abi);
        SetFallback(false);
        return FormattableString.Invariant($"NETWORK_LATENCY_NATIVE_OK abi=0x{abi:X8} scenarios={_scenarios} comparisons={_comparisons} diffs=0 boundaries={_boundaries} rawGuards={rawGuards} wrapperGuards={wrapperGuards} fallbacks={fallbacks}");
    }

    private static void Boundaries()
    {
        int start = _scenarios;
        Check(Array.Empty<double>(), 0, 1);
        Check(new[] { 5.0 }, 1, 1);
        Check(new[] { 1.0, 2.0 }, 2, 3);
        Check(new[] { -0.0, 0.0 }, 2, 2);
        Check(new[] { 0.0, -0.0 }, 2, 2);
        Check(new[] { double.NaN, 1.0, 2.0 }, 3, 3);
        Check(new[] { 1.0, double.NaN, 2.0 }, 3, 3);
        Check(new[] { double.NaN, double.NaN }, 2, 2);
        Check(new[] { double.NegativeInfinity, double.PositiveInfinity }, 2, 2);
        Check(new[] { double.MinValue, double.MaxValue }, 2, 2);
        Check(new[] { double.MaxValue, -double.MaxValue }, 2, 2);
        Check(new[] { -double.MaxValue, double.MaxValue }, 2, 2);
        Check(new[] { double.Epsilon, -double.Epsilon }, 2, 2);
        Check(new[] { BitConverter.Int64BitsToDouble(0x7FF8000000000001), 3.0 }, 2, 2);
        Check(new[] { BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000002)), 4.0 }, 2, 2);
        Check(Enumerable.Range(0, MaximumSamples).Select(i => (double)i).ToArray(), MaximumSamples, MaximumSamples);
        Check(Enumerable.Range(0, MaximumSamples).Select(i => i * 1.125).ToArray(), MaximumSamples, int.MaxValue);
        Check(new[] { 1.0, 2.0, 3.0, 4.0 }, 2, 4);
        Check(new[] { 1.0, 2.0, 3.0, 4.0 }, 0, 4);
        _boundaries = _scenarios - start;
    }

    private static void Check(double[] values, int count, int sent)
    {
        _scenarios++;
        NetworkLatencySummary expected = Original(values, count, sent);
        Require(RustNativeCore.TryNetworkLatencySummary(
            values, count, sent, out double minMs, out double avgMs, out double maxMs,
            out double jitterMs, out double lossPercent), $"native wrapper fell back at scenario {_scenarios}");
        CompareSummary(expected, new NetworkLatencySummary(minMs, avgMs, maxMs, jitterMs, lossPercent),
            $"wrapper scenario={_scenarios} count={count} sent={sent}");
        CompareSummary(expected, NetworkLatencySummaryPolicy.Summarize(values, count, sent),
            $"policy scenario={_scenarios} count={count} sent={sent}");

        SetFallback(true);
        CompareSummary(expected, NetworkLatencySummaryPolicy.Summarize(values, count, sent),
            $"managed fallback scenario={_scenarios} count={count} sent={sent}");
        SetFallback(false);
    }

    private static NetworkLatencySummary Original(double[] source, int count, int sent)
    {
        var values = source.Take(count).ToList();
        if (values.Count == 0)
            return new NetworkLatencySummary(0, 0, 0, 0, 100);
        double jitter = 0;
        if (values.Count > 1)
        {
            double sum = 0;
            for (int i = 1; i < values.Count; i++)
                sum += Math.Abs(values[i] - values[i - 1]);
            jitter = sum / (values.Count - 1);
        }
        return new NetworkLatencySummary(
            values.Min(), values.Average(), values.Max(), jitter,
            100.0 * (sent - values.Count) / sent);
    }

    private static int RawGuards()
    {
        var values = new[] { 1.0, 3.0, 2.0 };
        GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
        IntPtr output = Marshal.AllocHGlobal(40);
        try
        {
            IntPtr pointer = handle.AddrOfPinnedObject();
            int guards = 0;
            Require(raw_summary(IntPtr.Zero, 0, 3, output) == 1, "empty input");
            Require(ReadDouble(output, 4) == 100.0, "empty loss");
            guards++;

            Require(raw_summary(IntPtr.Zero, 0, 3, IntPtr.Zero) == -1, "null result");
            guards++;
            Require(raw_summary(IntPtr.Zero, 0, 3, IntPtr.Add(output, 1)) == -1, "misaligned result");
            guards++;
            Require(raw_summary(IntPtr.Zero, 1, 3, output) == -1, "null values");
            guards++;
            Require(raw_summary(IntPtr.Add(pointer, 1), 1, 3, output) == -1, "misaligned values");
            guards++;
            Require(raw_summary(pointer, MaximumSamples + 1, 64, output) == -1, "sample cap");
            guards++;
            Require(raw_summary(pointer, uint.MaxValue, int.MaxValue, output) == -1, "uint sample cap");
            guards++;
            Require(raw_summary(pointer, 0, 0, output) == -1, "zero sent");
            guards++;
            Require(raw_summary(pointer, 0, -1, output) == -1, "negative sent");
            guards++;
            Require(raw_summary(pointer, 2, 1, output) == -1, "count above sent");
            guards++;
            Require(raw_summary(IntPtr.Add(pointer, 1), 0, 3, output) == 1, "ignored empty input alignment");
            guards++;
            Require(raw_summary(pointer, 1, int.MaxValue, output) == 1, "maximum sent");
            guards++;

            NativeSummary summary = ReadSummary(output);
            CompareDouble(1.0, summary.MinMs, "raw min");
            CompareDouble(1.0, summary.AvgMs, "raw average");
            CompareDouble(1.0, summary.MaxMs, "raw max");
            CompareDouble(0.0, summary.JitterMs, "raw jitter");
            double expectedLoss = 100.0 * (int.MaxValue - 1) / (double)int.MaxValue;
            CompareDouble(expectedLoss, summary.LossPercent, "raw loss");
            return guards;
        }
        finally
        {
            Marshal.FreeHGlobal(output);
            handle.Free();
        }
    }

    private static int WrapperGuards()
    {
        var values = new[] { 1.0 };
        int guards = 0;
        Require(!RustNativeCore.TryNetworkLatencySummary(null!, 0, 1, out _, out _, out _, out _, out _), "null wrapper values");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, -1, 1, out _, out _, out _, out _, out _), "negative wrapper count");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, 2, 1, out _, out _, out _, out _, out _), "count beyond wrapper buffer");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, MaximumSamples + 1, MaximumSamples + 1, out _, out _, out _, out _, out _), "wrapper sample cap");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, 1, 0, out _, out _, out _, out _, out _), "zero wrapper sent");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, 1, -1, out _, out _, out _, out _, out _), "negative wrapper sent");
        guards++;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, 2, 1, out _, out _, out _, out _, out _), "wrapper count above sent");
        guards++;
        return guards;
    }

    private static int Fallbacks(int abi)
    {
        var values = new[] { 4.0, 1.0, 3.0 };
        NetworkLatencySummary expected = Original(values, values.Length, 5);
        int fallbacks = 0;
        RustNativeCore.ProbeVersion = RustNativeCore.NetworkLatencyAbi - 1;
        SetCache(-1);
        Require(!RustNativeCore.TryNetworkLatencySummary(values, values.Length, 5,
            out _, out _, out _, out _, out _), "old ABI wrapper must fall back");
        CompareSummary(expected, NetworkLatencySummaryPolicy.Summarize(values, values.Length, 5), "old ABI policy");
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        RustNativeCore.ProbeAvailable = false;
        Require(!RustNativeCore.TryNetworkLatencySummary(values, values.Length, 5,
            out _, out _, out _, out _, out _), "unavailable core wrapper must fall back");
        CompareSummary(expected, NetworkLatencySummaryPolicy.Summarize(values, values.Length, 5), "unavailable core policy");
        fallbacks++;

        RustNativeCore.ProbeAvailable = true;
        SetCache(0);
        Require(!RustNativeCore.TryNetworkLatencySummary(values, values.Length, 5,
            out _, out _, out _, out _, out _), "disabled cache wrapper must fall back");
        CompareSummary(expected, NetworkLatencySummaryPolicy.Summarize(values, values.Length, 5), "disabled cache policy");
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
        -1.0, -double.Epsilon, -0.0, 0.0, double.Epsilon,
        0.125, 0.3, 1.0, 1.125, 499.75
    };

    private static NativeSummary ReadSummary(IntPtr pointer) => new()
    {
        MinMs = ReadDouble(pointer, 0),
        AvgMs = ReadDouble(pointer, 1),
        MaxMs = ReadDouble(pointer, 2),
        JitterMs = ReadDouble(pointer, 3),
        LossPercent = ReadDouble(pointer, 4)
    };

    private static double ReadDouble(IntPtr pointer, int index) =>
        BitConverter.Int64BitsToDouble(Marshal.ReadInt64(pointer, index * 8));

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_networkLatencyAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetCache(int value) => CacheField().SetValue(null, value);

    private static void SetFallback(bool fallback)
    {
        CacheField().SetValue(null, fallback ? 0 : (RustNativeCore.ProbeVersion >= RustNativeCore.NetworkLatencyAbi ? 1 : -1));
        RustNativeCore.ProbeAvailable = true;
    }

    private static void CompareSummary(NetworkLatencySummary expected, NetworkLatencySummary actual, string label)
    {
        CompareDouble(expected.MinMs, actual.MinMs, $"{label} min expected={expected.MinMs:R} actual={actual.MinMs:R}");
        CompareDouble(expected.AvgMs, actual.AvgMs, $"{label} avg expected={expected.AvgMs:R} actual={actual.AvgMs:R}");
        CompareDouble(expected.MaxMs, actual.MaxMs, $"{label} max expected={expected.MaxMs:R} actual={actual.MaxMs:R}");
        CompareDouble(expected.JitterMs, actual.JitterMs, $"{label} jitter expected={expected.JitterMs:R} actual={actual.JitterMs:R}");
        CompareDouble(expected.LossPercent, actual.LossPercent, $"{label} loss expected={expected.LossPercent:R} actual={actual.LossPercent:R}");
    }

    private static void CompareDouble(double expected, double actual, string label)
    {
        _comparisons++;
        bool equal = double.IsNaN(expected)
            ? double.IsNaN(actual)
            : BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual);
        if (!equal)
            throw new InvalidOperationException($"Network latency mismatch at comparison {_comparisons} ({label}): managed=[{expected:R}], native=[{actual:R}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Network latency raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[NetworkLatencyProbe]::Run($Scenarios)
