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
        internal static int ProbeVersion = 0x000D5200;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiPerformanceExperimentCoordinator.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiExperimentLease.cs'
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

public static class AiExperimentLeaseProbe
{
    private static int _comparisons;
    private static int _boundaries;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_lease_expired_wall_clock", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_wall_clock(long lastTouchTicks, long nowTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_lease_expired_monotonic", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_monotonic(long touchedTicks, long nowTicks, long frequency);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_lease_may_expire", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_may_expire(uint flags);

    public static string Run(int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiExperimentLeaseAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int wallScenarios = WallClockScenarios();
        int monotonicScenarios = MonotonicScenarios();
        int mayExpireScenarios = MayExpireScenarios();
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
        return FormattableString.Invariant($"AI_EXPERIMENT_LEASE_NATIVE_OK abi=0x{abi:X8} wallScenarios={wallScenarios} monotonicScenarios={monotonicScenarios} mayExpireScenarios={mayExpireScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int WallClockScenarios()
    {
        DateTime baseline = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        var values = new List<(DateTime Last, DateTime Now)>
        {
            (DateTime.MinValue, DateTime.MinValue),
            (DateTime.MinValue, DateTime.MinValue.AddTicks(1)),
            (baseline, baseline),
            (DateTime.UnixEpoch, DateTime.UnixEpoch.AddMinutes(20)),
            (DateTime.MaxValue, DateTime.MaxValue)
        };
        long[] offsets =
        {
            -AiPerformanceExperimentCoordinator.LeaseTimeout.Ticks - 1,
            -AiPerformanceExperimentCoordinator.LeaseTimeout.Ticks,
            -AiPerformanceExperimentCoordinator.LeaseTimeout.Ticks + 1,
            -TimeSpan.TicksPerSecond, -1, 0, 1, TimeSpan.TicksPerSecond,
            AiPerformanceExperimentCoordinator.LeaseTimeout.Ticks,
            AiPerformanceExperimentCoordinator.LeaseTimeout.Ticks + 1
        };
        foreach (long offset in offsets)
            values.Add((baseline, baseline.AddTicks(offset)));

        var random = new Random(0x5100);
        for (int i = 0; i < 4096; i++)
        {
            long last = random.NextInt64(0, DateTime.MaxValue.Ticks + 1);
            long now = random.NextInt64(0, DateTime.MaxValue.Ticks + 1);
            values.Add((new DateTime(last, DateTimeKind.Utc), new DateTime(now, DateTimeKind.Utc)));
        }

        int scenarios = 0;
        foreach ((DateTime last, DateTime now) in values)
        {
            Compare(
                AiPerformanceExperimentCoordinator.ManagedIsLeaseExpired(last, now),
                WithNative(() => AiPerformanceExperimentCoordinator.IsLeaseExpired(last, now)),
                $"wall last={last.Ticks} now={now.Ticks}");
            scenarios++;
        }
        return scenarios;
    }

    private static int MonotonicScenarios()
    {
        long[] ticks =
        {
            long.MinValue, long.MinValue + 1, -1_000_003, -1, 0, 1,
            99_999, 100_000, 100_001, 12_000_000_000, long.MaxValue - 1, long.MaxValue
        };
        long[] frequencies = { long.MinValue, -1, 0, 1, 10_000, 10_000_000, long.MaxValue };
        int scenarios = 0;
        foreach (long touched in ticks)
        {
            foreach (long now in ticks)
            {
                foreach (long frequency in frequencies)
                {
                    Compare(
                        AiPerformanceExperimentCoordinator.ManagedIsMonotonicLeaseExpired(touched, now, frequency),
                        WithNative(() => AiPerformanceExperimentCoordinator.IsMonotonicLeaseExpired(touched, now, frequency)),
                        $"monotonic touched={touched} now={now} frequency={frequency}");
                    scenarios++;
                }
            }
        }

        var random = new Random(0x5200);
        for (int i = 0; i < 8192; i++)
        {
            long touched = random.NextInt64();
            long now = random.NextInt64();
            long frequency = random.NextInt64();
            Compare(
                AiPerformanceExperimentCoordinator.ManagedIsMonotonicLeaseExpired(touched, now, frequency),
                WithNative(() => AiPerformanceExperimentCoordinator.IsMonotonicLeaseExpired(touched, now, frequency)),
                $"monotonic-random touched={touched} now={now} frequency={frequency}");
            scenarios++;
        }
        return scenarios;
    }

    private static int MayExpireScenarios()
    {
        int scenarios = 0;
        for (uint flags = 0; flags <= 0x07; flags++)
        {
            bool owner = (flags & 1) != 0;
            bool lease = (flags & 2) != 0;
            bool elapsed = (flags & 4) != 0;
            Compare(
                AiPerformanceExperimentCoordinator.ManagedMayExpireLocalLease(owner, lease, elapsed),
                WithNative(() => AiPerformanceExperimentCoordinator.MayExpireLocalLease(owner, lease, elapsed)),
                $"may-expire flags={flags}");
            scenarios++;
        }
        return scenarios;
    }

    private static int Boundaries()
    {
        DateTime baseline = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        CheckWall(baseline, baseline.AddMinutes(20), 0, "Wall-clock exact timeout");
        CheckWall(baseline, baseline.AddMinutes(20).AddTicks(1), 1, "Wall-clock timeout plus one tick");
        CheckWall(DateTime.MinValue, DateTime.MaxValue, 0, "Wall-clock MinValue sentinel");
        CheckWall(baseline, baseline.AddTicks(-1), 0, "Wall-clock backward guard");
        CheckWall(DateTime.MinValue.AddTicks(1), DateTime.MaxValue, 1, "Wall-clock full range");

        const long frequency = 10_000_000;
        const long touched = 100_000;
        long atLimit = touched + 20 * 60 * frequency;
        CheckMonotonic(touched, atLimit, frequency, 0, "Monotonic exact timeout");
        CheckMonotonic(touched, atLimit + 1, frequency, 1, "Monotonic timeout plus one tick");
        CheckMonotonic(0, atLimit + 1, frequency, 0, "Monotonic zero touched guard");
        CheckMonotonic(touched, atLimit + 1, 0, 0, "Monotonic zero frequency guard");
        CheckMonotonic(touched, touched - 1, frequency, 0, "Monotonic backward guard");
        CheckMonotonic(long.MaxValue, long.MaxValue, long.MaxValue, 0, "Monotonic full range");

        CheckMayExpire(0x07, 0, "Live file lease blocks expiration");
        CheckMayExpire(0x05, 1, "Orphaned owner may expire");
        CheckMayExpire(0x04, 0, "No owner cannot expire");
        CheckMayExpire(0x01, 0, "Fresh owner cannot expire");
        return _boundaries;
    }

    private static void CheckWall(DateTime last, DateTime now, int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_wall_clock(last.Ticks, now.Ticks), label);
    }

    private static void CheckMonotonic(long touched, long now, long frequency, int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_monotonic(touched, now, frequency), label);
    }

    private static void CheckMayExpire(uint flags, int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_may_expire(flags), label);
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (long invalid in new[] { long.MinValue, -1, DateTime.MaxValue.Ticks + 1, long.MaxValue })
        {
            if (raw_wall_clock(invalid, 0) != -1 || raw_wall_clock(0, invalid) != -1)
                throw new InvalidOperationException("Invalid DateTime ticks were not fail-closed.");
            count += 2;
        }
        foreach (uint invalid in new[] { 8u, 0x10u, uint.MaxValue })
        {
            if (raw_may_expire(invalid) != -1)
                throw new InvalidOperationException("Unknown lease flag accepted.");
            count++;
        }
        foreach (long touched in new[] { long.MinValue, 0, 1, long.MaxValue })
        {
            foreach (long now in new[] { long.MinValue, 0, 1, long.MaxValue })
            {
                foreach (long frequency in new[] { long.MinValue, 0, 1, long.MaxValue })
                {
                    if (raw_monotonic(touched, now, frequency) is < 0 or > 1)
                        throw new InvalidOperationException("Monotonic result escaped its domain.");
                    count++;
                }
            }
        }
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try
        {
            CompareManagedFallback();
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiExperimentLeaseAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try
        {
            CompareManagedFallback();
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
            CompareManagedFallback();
            count++;
        }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static void CompareManagedFallback()
    {
        DateTime baseline = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        Compare(AiPerformanceExperimentCoordinator.ManagedIsLeaseExpired(baseline, baseline.AddMinutes(30)),
            AiPerformanceExperimentCoordinator.IsLeaseExpired(baseline, baseline.AddMinutes(30)), "unavailable wall-clock fallback");
        Compare(AiPerformanceExperimentCoordinator.ManagedIsMonotonicLeaseExpired(100_000, 12_000_100_000, 10_000_000),
            AiPerformanceExperimentCoordinator.IsMonotonicLeaseExpired(100_000, 12_000_100_000, 10_000_000), "unavailable monotonic fallback");
        Compare(AiPerformanceExperimentCoordinator.ManagedMayExpireLocalLease(true, false, true),
            AiPerformanceExperimentCoordinator.MayExpireLocalLease(true, false, true), "unavailable may-expire fallback");
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        DateTime baseline = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < rounds; i++)
        {
            long touched = 100_000 + (i % 1_000_000);
            long now = touched + (i % 15_000_000);
            long frequency = 10_000_000;
            DateTime last = baseline.AddTicks(i % 1_000_000);
            DateTime current = last.AddMinutes(i % 30);
            bool elapsed = (i & 1) == 0;
            if (native)
            {
                _sink ^= AiPerformanceExperimentCoordinator.IsLeaseExpired(last, current) ? 1 : 0;
                _sink ^= AiPerformanceExperimentCoordinator.IsMonotonicLeaseExpired(touched, now, frequency) ? 1 : 0;
                _sink ^= AiPerformanceExperimentCoordinator.MayExpireLocalLease(true, false, elapsed) ? 1 : 0;
            }
            else
            {
                _sink ^= AiPerformanceExperimentCoordinator.ManagedIsLeaseExpired(last, current) ? 1 : 0;
                _sink ^= AiPerformanceExperimentCoordinator.ManagedIsMonotonicLeaseExpired(touched, now, frequency) ? 1 : 0;
                _sink ^= AiPerformanceExperimentCoordinator.ManagedMayExpireLocalLease(true, false, elapsed) ? 1 : 0;
            }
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
            throw new InvalidOperationException($"Experiment lease mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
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
[AiExperimentLeaseProbe]::Run($Rounds, $Repeats)
