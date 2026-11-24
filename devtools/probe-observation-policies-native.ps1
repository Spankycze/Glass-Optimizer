param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 50000,
    [int]$Repeats = 5
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D4B00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiWorkingSetSamplingPolicy.cs',
    'src\SpankyhoOptimizer\Services\MemorySnapshotCachePolicy.cs',
    'src\SpankyhoOptimizer\Services\ThemesCacheLifetimePolicy.cs',
    'src\SpankyhoOptimizer\Services\OverviewTemperatureReadingPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.ObservationPolicies.cs'
)
$sources = ($sourcePaths | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class ObservationPoliciesProbe
{
    private const long MaxDateTicks = 3_155_378_975_999_999_999L;
    private static long _comparisons;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_overview_temperature_valid", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_raw_valid(byte present, double value, IntPtr output);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_overview_temperature_select_cpu", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_raw_select(byte bridgePresent, double bridge, byte fanPresent, double fan, IntPtr output);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_overview_average_active_fan_rpm", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_raw_average(IntPtr values, nuint length, IntPtr output);

    public static string Run(int scenarios, int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.ObservationPoliciesAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;
        AiWorkingSetSamplingPolicy.RunFunctionalSmoke();

        var random = new Random(0x0B51);
        int boundary = Boundaries();
        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            DateTime first = new DateTime(random.NextInt64(0, MaxDateTicks - 100_000_000), RandomKind(random));
            DateTime second = new DateTime(random.NextInt64(0, MaxDateTicks - 100_000_000), RandomKind(random));
            TimeSpan limit = random.Next(0, 8) switch
            {
                0 => TimeSpan.MinValue,
                1 => TimeSpan.MaxValue,
                2 => TimeSpan.FromSeconds(-2),
                3 => TimeSpan.FromSeconds(8),
                4 => TimeSpan.FromSeconds(20),
                _ => TimeSpan.FromTicks(random.NextInt64(-400_000_000, 400_000_001))
            };
            CheckBool(() => AiWorkingSetSamplingPolicy.ShouldRefresh(first, second));
            CheckBool(() => AiWorkingSetSamplingPolicy.IsFresh(first, second));
            CheckBool(() => MemorySnapshotCachePolicy.IsFresh(first, second, limit));
            CheckBool(() => ThemesCacheLifetimePolicy.IsFresh(first, second, limit));
            int callbackEpoch = random.Next(int.MinValue, int.MaxValue);
            int currentEpoch = random.Next(int.MinValue, int.MaxValue);
            bool windowClosing = random.Next(2) == 1;
            CheckBool(() => ThemesCacheLifetimePolicy.CanExpire(callbackEpoch, currentEpoch, windowClosing));
            CheckSmoothness(first, second, limit);
            CheckBool(() => OverviewTemperatureReadingPolicy.IsFresh(first, second, limit));
            int activeTick = random.Next(int.MinValue, int.MaxValue);
            CheckBool(() => OverviewTemperatureReadingPolicy.ShouldRead(activeTick));

            double? a = RandomTemperature(random);
            double? b = RandomTemperature(random);
            double? c = RandomTemperature(random);
            CheckNullable(() => OverviewTemperatureReadingPolicy.ValidTemperature(a));
            CheckNullable(() => OverviewTemperatureReadingPolicy.SelectCpu(a, b));
            CheckInt(() => OverviewTemperatureReadingPolicy.AvailableSensorCount(a, b, c));
            int count = random.Next(0, 65);
            var rpms = new int[count];
            for (int i = 0; i < rpms.Length; i++)
                rpms[i] = random.Next(0, 10) switch
                {
                    0 => -1,
                    1 => 0,
                    2 => 1,
                    3 => 2,
                    4 => 3,
                    5 => 6000,
                    6 => 6001,
                    7 => int.MinValue,
                    8 => int.MaxValue,
                    _ => random.Next(-100, 6101)
                };
            CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(rpms));
        }

        int rawGuards = RawGuards();
        int fallbacks = Fallbacks();
        var managed = new List<(double Ms, long Bytes)>();
        var native = new List<(double Ms, long Bytes)>();
        for (int repeat = 0; repeat < repeats; repeat++)
        {
            managed.Add(Measure(rounds, false));
            native.Add(Measure(rounds, true));
        }
        double managedMs = Median(managed.Select(x => x.Ms));
        double nativeMs = Median(native.Select(x => x.Ms));
        long managedBytes = (long)Median(managed.Select(x => (double)x.Bytes));
        long nativeBytes = (long)Median(native.Select(x => (double)x.Bytes));
        return FormattableString.Invariant($"OBSERVATION_POLICIES_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} comparisons={_comparisons} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static DateTimeKind RandomKind(Random random) => (DateTimeKind)random.Next(0, 3);

    private static double? RandomTemperature(Random random) => random.Next(0, 12) switch
    {
        0 => null,
        1 => double.NaN,
        2 => double.PositiveInfinity,
        3 => double.NegativeInfinity,
        4 => 5.0,
        5 => 125.0,
        6 => double.Epsilon,
        7 => -0.0,
        _ => random.NextDouble() * 140 - 10
    };

    private static void CheckBool(Func<bool> policy)
    {
        bool expected = WithManaged(policy);
        bool actual = WithNative(policy);
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"Boolean policy mismatch at comparison {_comparisons}: managed={expected}, native={actual}.");
    }

    private static void CheckNullable(Func<double?> policy)
    {
        double? expected = WithManaged(policy);
        double? actual = WithNative(policy);
        _comparisons++;
        if (Nullable.Equals(expected, actual))
            return;
        throw new InvalidOperationException($"Temperature policy mismatch: managed={expected}, native={actual}.");
    }

    private static void CheckNullable(Func<int?> policy)
    {
        int? expected = WithManaged(policy);
        int? actual = WithNative(policy);
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"RPM policy mismatch: managed={expected}, native={actual}.");
    }

    private static void CheckInt(Func<int> policy)
    {
        int expected = WithManaged(policy);
        int actual = WithNative(policy);
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"Sensor count mismatch: managed={expected}, native={actual}.");
    }

    private static void CheckSmoothness(DateTime updated, DateTime now, TimeSpan limit)
    {
        bool expected = updated.Kind == DateTimeKind.Utc && now.Kind == DateTimeKind.Utc &&
            updated != default && limit >= TimeSpan.Zero && now >= updated && now - updated <= limit;
        RustNativeCore.ProbeAvailable = true;
        if (!RustNativeCore.TrySmoothnessFresh(updated, now, limit, out bool actual))
            throw new InvalidOperationException("Native smoothness verdict unavailable.");
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"Smoothness mismatch: managed={expected}, native={actual}.");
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

    private static int Boundaries()
    {
        var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        int count = 0;
        void Bool(Func<bool> policy) { CheckBool(policy); count++; }
        Bool(() => AiWorkingSetSamplingPolicy.ShouldRefresh(default, now));
        Bool(() => AiWorkingSetSamplingPolicy.ShouldRefresh(now, now.AddSeconds(7)));
        Bool(() => AiWorkingSetSamplingPolicy.ShouldRefresh(now, now.AddSeconds(8)));
        Bool(() => AiWorkingSetSamplingPolicy.ShouldRefresh(now, now.AddSeconds(-1)));
        Bool(() => AiWorkingSetSamplingPolicy.IsFresh(default, now));
        Bool(() => AiWorkingSetSamplingPolicy.IsFresh(now.AddSeconds(-20), now));
        Bool(() => AiWorkingSetSamplingPolicy.IsFresh(now.AddSeconds(-20).AddTicks(-1), now));
        Bool(() => AiWorkingSetSamplingPolicy.IsFresh(now.AddTicks(1), now));
        Bool(() => MemorySnapshotCachePolicy.IsFresh(default, now, TimeSpan.FromSeconds(10)));
        Bool(() => MemorySnapshotCachePolicy.IsFresh(now.AddSeconds(-10), now, TimeSpan.FromSeconds(10)));
        Bool(() => ThemesCacheLifetimePolicy.IsFresh(now, now, TimeSpan.Zero));
        Bool(() => ThemesCacheLifetimePolicy.CanExpire(4, 4, false));
        Bool(() => ThemesCacheLifetimePolicy.CanExpire(4, 4, true));
        Bool(() => ThemesCacheLifetimePolicy.CanExpire(4, 5, false));
        Bool(() => OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(-2), now, TimeSpan.FromSeconds(16)));
        Bool(() => OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(2), now, TimeSpan.FromSeconds(16)));
        Bool(() => OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(2).AddTicks(1), now, TimeSpan.FromSeconds(16)));
        Bool(() => OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(-16), now, TimeSpan.FromSeconds(16)));
        Bool(() => OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(-16).AddTicks(-1), now, TimeSpan.FromSeconds(16)));
        Bool(() => OverviewTemperatureReadingPolicy.ShouldRead(-1));
        Bool(() => OverviewTemperatureReadingPolicy.ShouldRead(0));
        Bool(() => OverviewTemperatureReadingPolicy.ShouldRead(2));
        Bool(() => OverviewTemperatureReadingPolicy.ShouldRead(4));
        Bool(() => OverviewTemperatureReadingPolicy.ShouldRead(8));
        CheckSmoothness(now, now, TimeSpan.FromMinutes(2)); count++;
        CheckSmoothness(DateTime.SpecifyKind(now, DateTimeKind.Local), now, TimeSpan.FromMinutes(2)); count++;
        CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(null)); count++;
        CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(Array.Empty<int>())); count++;
        CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(new[] { 1, 2 })); count++;
        CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(new[] { 2, 3 })); count++;
        CheckNullable(() => OverviewTemperatureReadingPolicy.AverageActiveFanRpm(new[] { -1, 0, 6001 })); count++;
        return count;
    }

    private static int RawGuards()
    {
        int guards = 0;
        if (probe_raw_valid(1, 50, IntPtr.Zero) != -1) throw new InvalidOperationException("Null temperature output accepted.");
        guards++;
        if (probe_raw_valid(1, 50, new IntPtr(3)) != -1) throw new InvalidOperationException("Misaligned temperature output accepted.");
        guards++;
        var output = new[] { 0.0 };
        var outputHandle = GCHandle.Alloc(output, GCHandleType.Pinned);
        try
        {
            if (probe_raw_valid(2, 50, outputHandle.AddrOfPinnedObject()) != -1)
                throw new InvalidOperationException("Invalid presence flag was not rejected.");
            guards++;
            if (probe_raw_select(0, 0, 2, 50, outputHandle.AddrOfPinnedObject()) != -1)
                throw new InvalidOperationException("Invalid fan presence flag was not rejected.");
            guards++;
            if (probe_raw_average(IntPtr.Zero, 1, outputHandle.AddrOfPinnedObject()) != -1)
                throw new InvalidOperationException("Null RPM input accepted.");
            guards++;
            if (probe_raw_average(outputHandle.AddrOfPinnedObject(), nuint.MaxValue, outputHandle.AddrOfPinnedObject()) != -1)
                throw new InvalidOperationException("Overflowing RPM length accepted.");
            guards++;
        }
        finally { outputHandle.Free(); }
        if (probe_raw_average(IntPtr.Zero, 0, IntPtr.Zero) != -1)
            throw new InvalidOperationException("Null RPM output accepted.");
        guards++;
        var rpms = new[] { 1000, 2000 };
        var handle = GCHandle.Alloc(rpms, GCHandleType.Pinned);
        try
        {
            IntPtr pointer = handle.AddrOfPinnedObject();
            if (probe_raw_average(pointer, 2, pointer) != -1)
                throw new InvalidOperationException("Overlapping RPM buffers accepted.");
            guards++;
            if (probe_raw_average(pointer, 2, new IntPtr(pointer.ToInt64() + 1)) != -1)
                throw new InvalidOperationException("Misaligned RPM output accepted.");
            guards++;
        }
        finally { handle.Free(); }
        return guards;
    }

    private static int Fallbacks()
    {
        var field = typeof(RustNativeCore).GetField("_observationPoliciesAbi", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        try
        {
            RustNativeCore.ProbeVersion = RustNativeCore.ObservationPoliciesAbi - 1;
            field.SetValue(null, -1);
            var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
            if (!AiWorkingSetSamplingPolicy.ShouldRefresh(default, now) ||
                OverviewTemperatureReadingPolicy.ValidTemperature(50) != 50 ||
                OverviewTemperatureReadingPolicy.AverageActiveFanRpm(new[] { 1000, 2000 }) != 1500)
                throw new InvalidOperationException("Old-ABI managed fallback failed.");
            return 3;
        }
        finally
        {
            RustNativeCore.ProbeVersion = probe_native_version();
            field.SetValue(null, original);
        }
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        var rpms = new[] { 1200, 1350, 0, 1400, 6001, 1250, -1, 1300, 1450, 1500, 1550, 1600 };
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            _sink ^= AiWorkingSetSamplingPolicy.ShouldRefresh(now.AddSeconds(-9), now) ? 1 : 0;
            _sink ^= AiWorkingSetSamplingPolicy.IsFresh(now.AddSeconds(-10), now) ? 1 : 0;
            _sink ^= MemorySnapshotCachePolicy.IsFresh(now.AddSeconds(-5), now, TimeSpan.FromSeconds(10)) ? 1 : 0;
            _sink ^= ThemesCacheLifetimePolicy.IsFresh(now.AddSeconds(-5), now, TimeSpan.FromSeconds(8)) ? 1 : 0;
            _sink ^= ThemesCacheLifetimePolicy.CanExpire(3, 3, false) ? 1 : 0;
            _sink ^= OverviewTemperatureReadingPolicy.ShouldRead(i & 15) ? 1 : 0;
            _sink ^= OverviewTemperatureReadingPolicy.IsFresh(now.AddSeconds(-5), now, TimeSpan.FromSeconds(16)) ? 1 : 0;
            _sink ^= OverviewTemperatureReadingPolicy.ValidTemperature(50 + (i & 1)).HasValue ? 1 : 0;
            _sink ^= OverviewTemperatureReadingPolicy.SelectCpu(null, 55).HasValue ? 1 : 0;
            _sink ^= OverviewTemperatureReadingPolicy.AverageActiveFanRpm(rpms) ?? 0;
            _sink ^= OverviewTemperatureReadingPolicy.AvailableSensorCount(50, null, 60);
            if (native)
            {
                if (!RustNativeCore.TrySmoothnessFresh(now.AddSeconds(-5), now, TimeSpan.FromMinutes(2), out bool fresh) || !fresh)
                    throw new InvalidOperationException("Native smoothness benchmark failed.");
                _sink ^= 1;
            }
            else
            {
                _sink ^= now.Kind == DateTimeKind.Utc && now.AddSeconds(-5) <= now && now - now.AddSeconds(-5) <= TimeSpan.FromMinutes(2) ? 1 : 0;
            }
        }
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double Median(System.Collections.Generic.IEnumerable<double> values)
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
[ObservationPoliciesProbe]::Run($Scenarios, $Rounds, $Repeats)
