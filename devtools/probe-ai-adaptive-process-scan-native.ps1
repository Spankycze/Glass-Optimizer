param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 100000,
    [int]$Repeats = 5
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
        internal static int ProbeVersion = 0x000D4E00;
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
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiAdaptiveProcessScanPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiAdaptiveProcessScan.cs'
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
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class AiAdaptiveProcessScanProbe
{
    private const long MaxDateTicks = 3_155_378_975_999_999_999L;
    private static long _comparisons;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scan_interval_seconds", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_interval(int workload, byte gameActive, byte hasCpu,
        double cpuPercent, byte away);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scan_can_reuse", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_can_reuse(long last, long now, long interval,
        int previousPid, int currentPid, byte hasWindow, IntPtr previousWindow, IntPtr currentWindow);

    public static string Run(int scenarios, int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiAdaptiveProcessScanAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int boundary = Boundaries();
        var random = new Random(0xA5CA1);
        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            AiWorkloadClass workload = (AiWorkloadClass)RandomInt(random);
            bool game = random.Next(2) == 1;
            bool away = random.Next(2) == 1;
            double? cpu = RandomCpu(random);
            Check(() => AiAdaptiveProcessScanPolicy.Interval(workload, game, cpu, away));

            long previous = RandomLong(random);
            long current = RandomLong(random);
            long frequency = RandomFrequency(random);
            CheckBits(() => AiAdaptiveProcessScanPolicy.CpuWindowSeconds(previous, current, frequency));
            Check(() => AiAdaptiveProcessScanPolicy.CpuWindowComparable(previous, current, frequency));

            IntPtr beforeHandle = new(random.Next(4) == 0 ? 0 : RandomPositiveLong(random));
            IntPtr afterHandle = random.Next(3) == 0 ? beforeHandle : new(RandomPositiveLong(random));
            int beforePid = RandomInt(random);
            int afterPid = random.Next(3) == 0 ? beforePid : RandomInt(random);
            Check(() => AiAdaptiveProcessScanPolicy.SameForegroundDuringScan(
                (beforeHandle, beforePid), (afterHandle, afterPid)));

            DateTime last = RandomDate(random);
            DateTime now = RandomDate(random);
            TimeSpan interval = new(random.NextInt64(long.MinValue, long.MaxValue));
            int previousPid = RandomInt(random);
            int currentPid = random.Next(3) == 0 ? previousPid : RandomInt(random);
            Check(() => AiAdaptiveProcessScanPolicy.CanReuse(
                last, now, interval, previousPid, currentPid));

            IntPtr previousWindow = new(random.Next(4) == 0 ? 0 : RandomPositiveLong(random));
            IntPtr currentWindow = random.Next(3) == 0 ? previousWindow : new(RandomPositiveLong(random));
            Check(() => AiAdaptiveProcessScanPolicy.CanReuse(
                last, now, interval, previousPid, currentPid, previousWindow, currentWindow));
        }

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
        return FormattableString.Invariant($"AI_ADAPTIVE_PROCESS_SCAN_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} comparisons={_comparisons} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int Boundaries()
    {
        int count = 0;
        double?[] loads = { null, double.NaN, double.PositiveInfinity, double.NegativeInfinity,
            -1d, -0d, 0d, 24.999999999d, 25d, 25.000000001d, 100d };
        for (int workload = -1; workload <= 5; workload++)
        {
            foreach (bool game in new[] { false, true })
            foreach (bool away in new[] { false, true })
            foreach (double? load in loads)
            {
                Check(() => AiAdaptiveProcessScanPolicy.Interval((AiWorkloadClass)workload, game, load, away));
                count++;
            }
        }

        (long Previous, long Current, long Frequency)[] windows = {
            (long.MinValue, long.MaxValue, 1), (-1, 1, 1), (0, 1, 1), (1, 1, 1),
            (1, 0, 1), (1, 2, 0), (1, 2, -1), (1, 2, 1),
            (1, 2_500_001, 10_000_000), (1, 600_000_001, 10_000_000),
            (1, 600_000_002, 10_000_000), (long.MaxValue - 1, long.MaxValue, 1),
            (4_000_000_000, 4_000_000_001, 10_000_000)
        };
        foreach (var window in windows)
        {
            CheckBits(() => AiAdaptiveProcessScanPolicy.CpuWindowSeconds(
                window.Previous, window.Current, window.Frequency));
            Check(() => AiAdaptiveProcessScanPolicy.CpuWindowComparable(
                window.Previous, window.Current, window.Frequency));
            count += 2;
        }

        (IntPtr Before, int BeforePid, IntPtr After, int AfterPid)[] foregrounds = {
            (IntPtr.Zero, 1, IntPtr.Zero, 1), (new(1), 0, new(1), 0),
            (new(1), 1, new(1), 1), (new(1), 1, new(2), 1),
            (new(1), 1, new(1), 2), (new(1), -1, new(1), -1),
            (new(1), int.MaxValue, new(1), int.MaxValue)
        };
        foreach (var row in foregrounds)
        {
            Check(() => AiAdaptiveProcessScanPolicy.SameForegroundDuringScan(
                (row.Before, row.BeforePid), (row.After, row.AfterPid)));
            count++;
        }

        DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        TimeSpan interval = TimeSpan.FromSeconds(4);
        DateTime[] lasts = { DateTime.MinValue, now.AddSeconds(-5), now, now.AddTicks(1),
            now.AddSeconds(-4), now.AddSeconds(-4).AddTicks(-1), DateTime.MaxValue };
        int[] pids = { int.MinValue, -1, 0, 1, 2, int.MaxValue };
        IntPtr[] handles = { IntPtr.Zero, new(1), new(2), new(-1) };
        foreach (DateTime last in lasts)
        foreach (int previousPid in pids)
        foreach (int currentPid in new[] { previousPid, previousPid == int.MaxValue ? 1 : previousPid + 1 })
        {
            Check(() => AiAdaptiveProcessScanPolicy.CanReuse(last, now, interval, previousPid, currentPid));
            foreach (IntPtr previousWindow in handles)
            foreach (IntPtr currentWindow in handles)
            {
                Check(() => AiAdaptiveProcessScanPolicy.CanReuse(
                    last, now, interval, previousPid, currentPid, previousWindow, currentWindow));
                count++;
            }
            count++;
        }
        foreach (TimeSpan edge in new[] { TimeSpan.MinValue, TimeSpan.FromTicks(-1),
                     TimeSpan.Zero, TimeSpan.FromTicks(1), TimeSpan.MaxValue })
        {
            Check(() => AiAdaptiveProcessScanPolicy.CanReuse(
                now.AddSeconds(-1), now, edge, 7, 7));
            Check(() => AiAdaptiveProcessScanPolicy.CanReuse(
                now.AddSeconds(-1), now, edge, 7, 7, new(11), new(11)));
            count += 2;
        }
        return count;
    }

    private static int RawGuards()
    {
        int count = 0;
        if (raw_interval(0, 2, 0, 0, 0) != -1) throw new InvalidOperationException("Invalid game flag accepted."); count++;
        if (raw_interval(0, 0, 2, 0, 0) != -1) throw new InvalidOperationException("Invalid CPU presence accepted."); count++;
        if (raw_interval(0, 0, 0, 0, 2) != -1) throw new InvalidOperationException("Invalid away flag accepted."); count++;
        if (raw_interval(0, 0, 1, double.NaN, 0) != 2) throw new InvalidOperationException("NaN did not take fast path."); count++;
        if (raw_can_reuse(1, 2, 10, 1, 1, 2, 1, 1) != -1) throw new InvalidOperationException("Invalid window flag accepted."); count++;
        if (raw_can_reuse(-1, 2, 10, 1, 1, 0, 0, 0) != -1) throw new InvalidOperationException("Negative sample timestamp accepted."); count++;
        if (raw_can_reuse(1, MaxDateTicks + 1, 10, 1, 1, 0, 0, 0) != -1) throw new InvalidOperationException("Future DateTime tick accepted."); count++;
        if (raw_can_reuse(1, 2, 10, 1, 1, 1, 0, 0) != 0) throw new InvalidOperationException("Zero window accepted."); count++;
        if (raw_can_reuse(1, 2, 10, 1, 1, 1, 5, 5) != 1) throw new InvalidOperationException("Valid window rejected."); count++;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try
        {
            if (AiAdaptiveProcessScanPolicy.Interval(AiWorkloadClass.Interactive, false, 1d) != TimeSpan.FromSeconds(4) ||
                AiAdaptiveProcessScanPolicy.CpuWindowSeconds(1, 2, 1) != 1d ||
                !AiAdaptiveProcessScanPolicy.CpuWindowComparable(1, 2, 1))
                throw new InvalidOperationException("Unavailable-core fallback failed.");
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiAdaptiveProcessScanAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try
        {
            if (AiAdaptiveProcessScanPolicy.Interval(AiWorkloadClass.Idle, false, 1d, true) != TimeSpan.FromSeconds(15))
                throw new InvalidOperationException("Old-ABI fallback failed.");
            count++;
        }
        finally
        {
            RustNativeCore.ProbeVersion = abi;
            field.SetValue(null, original);
        }

        field.SetValue(null, 0);
        try
        {
            PropertyInfo available = typeof(RustNativeCore).GetProperty("AiAdaptiveProcessScanAvailable",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            if ((bool)available.GetValue(null)! ||
                !AiAdaptiveProcessScanPolicy.SameForegroundDuringScan((new(1), 1), (new(1), 1)))
                throw new InvalidOperationException("Disabled-feature fallback failed.");
            count++;
        }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static int RandomInt(Random random) => random.Next(0, 12) switch
    {
        0 => int.MinValue,
        1 => int.MaxValue,
        2 => -1,
        3 => 0,
        4 => 1,
        5 => 2,
        6 => 3,
        7 => 4,
        8 => 5,
        9 => int.MaxValue / 2,
        10 => -random.Next(1, 1000),
        _ => random.Next(-1000, 1001)
    };

    private static long RandomLong(Random random) => random.Next(0, 10) switch
    {
        0 => long.MinValue,
        1 => long.MaxValue,
        2 => -1,
        3 => 0,
        4 => 1,
        5 => MaxDateTicks,
        6 => MaxDateTicks + 1,
        7 => 4_000_000_000 + random.NextInt64(-1000, 1001),
        8 => random.NextInt64(0, MaxDateTicks),
        _ => random.NextInt64(long.MinValue, long.MaxValue)
    };

    private static long RandomPositiveLong(Random random) => random.NextInt64(1, long.MaxValue);
    private static long RandomFrequency(Random random) => random.Next(0, 8) switch
    {
        0 => long.MinValue,
        1 => -1,
        2 => 0,
        3 => 1,
        4 => 10_000_000,
        5 => 1_000_000_000,
        6 => long.MaxValue,
        _ => random.NextInt64(1, long.MaxValue)
    };

    private static double? RandomCpu(Random random)
    {
        if (random.Next(8) == 0) return null;
        return random.Next(0, 12) switch
        {
            0 => double.NaN,
            1 => double.PositiveInfinity,
            2 => double.NegativeInfinity,
            3 => -1d,
            4 => -0d,
            5 => 0d,
            6 => 24.999999999d,
            7 => 25d,
            8 => 25.000000001d,
            9 => double.MaxValue,
            10 => double.MinValue,
            _ => random.NextDouble() * 100d
        };
    }

    private static DateTime RandomDate(Random random) =>
        new(random.NextInt64(0, MaxDateTicks), (DateTimeKind)random.Next(0, 3));

    private static void Check<T>(Func<T> policy)
    {
        T expected = WithManaged(policy);
        T actual = WithNative(policy);
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Scan policy mismatch at comparison {_comparisons}: managed={expected}, native={actual}.");
    }

    private static void CheckBits(Func<double> policy)
    {
        double expected = WithManaged(policy);
        double actual = WithNative(policy);
        _comparisons++;
        if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
            throw new InvalidOperationException($"CPU window mismatch at comparison {_comparisons}: managed={expected:R}, native={actual:R}.");
    }

    private static T WithManaged<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = false;
        try { return policy(); }
        finally { RustNativeCore.ProbeAvailable = true; }
    }

    private static T WithNative<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = true;
        return policy();
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        DateTime last = now.AddSeconds(-1);
        TimeSpan interval = TimeSpan.FromSeconds(4);
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            _sink ^= AiAdaptiveProcessScanPolicy.Interval(AiWorkloadClass.Background, false, 1d).Ticks.GetHashCode();
            _sink ^= AiAdaptiveProcessScanPolicy.CpuWindowSeconds(1, 10_000_001, 10_000_000).GetHashCode();
            _sink ^= AiAdaptiveProcessScanPolicy.CpuWindowComparable(1, 10_000_001, 10_000_000) ? 1 : 0;
            _sink ^= AiAdaptiveProcessScanPolicy.SameForegroundDuringScan((new(1), 7), (new(1), 7)) ? 1 : 0;
            _sink ^= AiAdaptiveProcessScanPolicy.CanReuse(last, now, interval, 7, 7) ? 1 : 0;
            _sink ^= AiAdaptiveProcessScanPolicy.CanReuse(last, now, interval, 7, 7, new(1), new(1)) ? 1 : 0;
        }
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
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
[AiAdaptiveProcessScanProbe]::Run($Scenarios, $Rounds, $Repeats)
