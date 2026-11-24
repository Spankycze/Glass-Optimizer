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
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D4F00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\FanWatchdogLoopPolicy.cs',
    'src\SpankyhoOptimizer\Services\AiMaintenanceServiceStartPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.FanWatchdogServiceStart.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
public static class FanWatchdogServiceStartProbe
{
    private const long MaxDateTicks = 3_155_378_975_999_999_999L;
    private static long _comparisons;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_fan_watchdog_should_restart", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_should_restart(byte fresh);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_fan_watchdog_periodic_work_due", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_periodic_due(long last, long now, long interval);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_fan_watchdog_matches_process_start", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_matches_start(long started, long heartbeat);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_fan_watchdog_heartbeat_timestamp_fresh", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_heartbeat_fresh(long written, long now, long maxAge);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_service_start_normalize", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_normalize_start(int value);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_service_start_retain_unknown", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_retain_unknown(int value);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_service_start_block_reason", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_block_reason(int live, byte hasExpected, int expected);

    public static string Run(int scenarios, int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.FanWatchdogServiceStartAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int boundary = Boundaries();
        var random = new Random(0xFA11);
        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            bool fresh = random.Next(2) == 1;
            Check(() => FanWatchdogLoopPolicy.ShouldRestartAgent(fresh),
                () => FanWatchdogLoopPolicy.ManagedShouldRestartAgent(fresh));

            DateTime last = RandomDate(random);
            DateTime now = RandomDate(random);
            TimeSpan interval = RandomTimeSpan(random);
            Check(() => FanWatchdogLoopPolicy.IsPeriodicWorkDue(last, now, interval),
                () => FanWatchdogLoopPolicy.ManagedIsPeriodicWorkDue(last, now, interval));

            DateTime started = RandomDate(random);
            DateTime heartbeat = RandomDate(random);
            Check(() => FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(started, heartbeat),
                () => FanWatchdogLoopPolicy.ManagedMatchesHeartbeatProcessStart(started, heartbeat));

            DateTime written = RandomDate(random);
            DateTime current = RandomDate(random);
            TimeSpan maxAge = RandomTimeSpan(random);
            Check(() => FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(written, current, maxAge),
                () => FanWatchdogLoopPolicy.ManagedIsHeartbeatTimestampFresh(written, current, maxAge));

            object? raw = RandomRawStart(random);
            Check(() => AiMaintenanceServiceStartPolicy.NormalizeStartValue(raw),
                () => AiMaintenanceServiceStartPolicy.ManagedNormalizeStartValue(raw));

            int live = random.Next(-3, 8);
            Check(() => AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(live),
                () => AiMaintenanceServiceStartPolicy.ManagedMustRetainOwnerOnUnknownStart(live));

            int? expected = random.Next(4) == 0 ? null : random.Next(-2, 7);
            Check(() => AiMaintenanceServiceStartPolicy.BlockReason(live, expected),
                () => AiMaintenanceServiceStartPolicy.ManagedBlockReason(live, expected));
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
        return FormattableString.Invariant($"FAN_WATCHDOG_SERVICE_START_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} comparisons={_comparisons} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int Boundaries()
    {
        int count = 0;
        foreach (bool fresh in new[] { false, true })
        {
            Check(() => FanWatchdogLoopPolicy.ShouldRestartAgent(fresh),
                () => FanWatchdogLoopPolicy.ManagedShouldRestartAgent(fresh));
            count++;
        }

        DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        DateTime[] lasts = { DateTime.MinValue, now, now.AddTicks(1), now.AddTicks(-1),
            now.AddSeconds(-10), now.AddSeconds(-10).AddTicks(-1), DateTime.MaxValue };
        TimeSpan[] intervals = { TimeSpan.MinValue, TimeSpan.FromTicks(-1), TimeSpan.Zero,
            TimeSpan.FromTicks(1), TimeSpan.FromSeconds(10),
            TimeSpan.FromTicks(TimeSpan.FromSeconds(10).Ticks + 1), TimeSpan.MaxValue };
        foreach (DateTime last in lasts)
        foreach (TimeSpan interval in intervals)
        {
            Check(() => FanWatchdogLoopPolicy.IsPeriodicWorkDue(last, now, interval),
                () => FanWatchdogLoopPolicy.ManagedIsPeriodicWorkDue(last, now, interval));
            count++;
        }

        DateTime[] starts = { DateTime.MinValue, now.AddSeconds(-3), now.AddSeconds(-2),
            now.AddSeconds(-2).AddTicks(-1), now, now.AddSeconds(1), DateTime.MaxValue };
        DateTime[] heartbeats = { DateTime.MinValue, now.AddSeconds(-3), now.AddSeconds(-2),
            now.AddSeconds(-2).AddTicks(-1), now, now.AddSeconds(1), DateTime.MaxValue.AddSeconds(-2) };
        foreach (DateTime started in starts)
        foreach (DateTime heartbeat in heartbeats)
        {
            Check(() => FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(started, heartbeat),
                () => FanWatchdogLoopPolicy.ManagedMatchesHeartbeatProcessStart(started, heartbeat));
            count++;
        }

        DateTime[] writings = { DateTime.MinValue, now.AddSeconds(-31), now.AddSeconds(-30),
            now.AddSeconds(-30).AddTicks(1), now.AddSeconds(-2), now.AddSeconds(-1), now,
            now.AddSeconds(1), now.AddSeconds(2), now.AddSeconds(2).AddTicks(1),
            DateTime.MaxValue.AddSeconds(-2) };
        TimeSpan[] ages = { TimeSpan.MinValue, TimeSpan.FromTicks(-1), TimeSpan.Zero,
            TimeSpan.FromTicks(1), TimeSpan.FromSeconds(30),
            TimeSpan.FromTicks(TimeSpan.FromSeconds(30).Ticks + 1),
            TimeSpan.MaxValue };
        foreach (DateTime written in writings)
        foreach (TimeSpan maxAge in ages)
        {
            Check(() => FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(written, now, maxAge),
                () => FanWatchdogLoopPolicy.ManagedIsHeartbeatTimestampFresh(written, now, maxAge));
            count++;
        }

        CheckOverflowFallback(
            () => FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(now, DateTime.MaxValue),
            () => FanWatchdogLoopPolicy.ManagedMatchesHeartbeatProcessStart(now, DateTime.MaxValue));
        CheckOverflowFallback(
            () => FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(
                now, DateTime.MaxValue, TimeSpan.FromSeconds(1)),
            () => FanWatchdogLoopPolicy.ManagedIsHeartbeatTimestampFresh(
                now, DateTime.MaxValue, TimeSpan.FromSeconds(1)));
        count += 2;

        object?[] rawStarts = { null, -1, 0, 1, 2, 3, 4, 5, 2L, "2", 2d, true };
        foreach (object? raw in rawStarts)
        {
            Check(() => AiMaintenanceServiceStartPolicy.NormalizeStartValue(raw),
                () => AiMaintenanceServiceStartPolicy.ManagedNormalizeStartValue(raw));
            count++;
        }

        int[] liveStarts = { int.MinValue, -2, -1, 0, 1, 2, 3, 4, 5, 6, int.MaxValue };
        foreach (int live in liveStarts)
        {
            Check(() => AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(live),
                () => AiMaintenanceServiceStartPolicy.ManagedMustRetainOwnerOnUnknownStart(live));
            count++;
        }

        int?[] expectedStarts = { null, int.MinValue, -1, 0, 1, 2, 3, 4, 5, int.MaxValue };
        foreach (int live in liveStarts)
        foreach (int? expected in expectedStarts)
        {
            Check(() => AiMaintenanceServiceStartPolicy.BlockReason(live, expected),
                () => AiMaintenanceServiceStartPolicy.ManagedBlockReason(live, expected));
            count++;
        }
        return count;
    }

    private static int RawGuards()
    {
        int count = 0;
        if (raw_should_restart(2) != -1) throw new InvalidOperationException("Invalid heartbeat flag accepted."); count++;
        if (raw_periodic_due(-1, 1, 1) != -1) throw new InvalidOperationException("Negative periodic timestamp accepted."); count++;
        if (raw_periodic_due(1, MaxDateTicks + 1, 1) != -1) throw new InvalidOperationException("Future periodic timestamp accepted."); count++;
        if (raw_matches_start(-1, 1) != -1) throw new InvalidOperationException("Negative process start accepted."); count++;
        if (raw_matches_start(1, MaxDateTicks) != -1) throw new InvalidOperationException("Overflowing process-start skew accepted."); count++;
        if (raw_heartbeat_fresh(-1, 1, 1) != -1) throw new InvalidOperationException("Negative heartbeat timestamp accepted."); count++;
        if (raw_heartbeat_fresh(1, MaxDateTicks, 1) != -1) throw new InvalidOperationException("Overflowing heartbeat skew accepted."); count++;
        if (raw_normalize_start(int.MinValue) != -1) throw new InvalidOperationException("Invalid minimum Start normalized."); count++;
        if (raw_normalize_start(int.MaxValue) != -1) throw new InvalidOperationException("Invalid maximum Start normalized."); count++;
        if (raw_normalize_start(4) != 4) throw new InvalidOperationException("Valid Start rejected."); count++;
        if (raw_retain_unknown(int.MinValue) != 1) throw new InvalidOperationException("Unknown minimum Start not retained."); count++;
        if (raw_retain_unknown(int.MaxValue) != 1) throw new InvalidOperationException("Unknown maximum Start not retained."); count++;
        if (raw_retain_unknown(4) != 0) throw new InvalidOperationException("Valid Start retained as unknown."); count++;
        if (raw_block_reason(2, 2, 2) != -1) throw new InvalidOperationException("Invalid expected flag accepted."); count++;
        if (raw_block_reason(4, 0, 0) != 1) throw new InvalidOperationException("Unsupported Start not blocked."); count++;
        if (raw_block_reason(2, 1, 3) != 2) throw new InvalidOperationException("External Start change not blocked."); count++;
        if (raw_block_reason(2, 0, 0) != 0) throw new InvalidOperationException("Valid Start blocked."); count++;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try
        {
            if (FanWatchdogLoopPolicy.ShouldRestartAgent(false) != true ||
                !FanWatchdogLoopPolicy.IsPeriodicWorkDue(DateTime.MinValue, DateTime.UtcNow, TimeSpan.Zero) ||
                AiMaintenanceServiceStartPolicy.NormalizeStartValue(3) != 3 ||
                AiMaintenanceServiceStartPolicy.BlockReason(4, null) == null)
                throw new InvalidOperationException("Unavailable-core fallback failed.");
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_fanWatchdogServiceStartAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try
        {
            if (FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(DateTime.UtcNow, DateTime.UtcNow) != true ||
                !AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(-1))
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
            if (FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(DateTime.UtcNow, DateTime.UtcNow, TimeSpan.FromSeconds(1)) != true ||
                AiMaintenanceServiceStartPolicy.NormalizeStartValue(9) != -1)
                throw new InvalidOperationException("Disabled-feature fallback failed.");
            count++;
        }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        RustNativeCore.ProbeAvailable = native;
        DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        DateTime last = now.AddSeconds(-16);
        DateTime started = now.AddSeconds(-4);
        DateTime heartbeat = now.AddSeconds(-1);
        TimeSpan interval = TimeSpan.FromSeconds(15);
        TimeSpan maxAge = TimeSpan.FromSeconds(30);
        object raw = 3;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int sink = 0;
        for (int i = 0; i < rounds; i++)
        {
            sink ^= FanWatchdogLoopPolicy.ShouldRestartAgent((i & 1) == 0) ? 1 : 0;
            sink ^= FanWatchdogLoopPolicy.IsPeriodicWorkDue(last, now, interval) ? 2 : 0;
            sink ^= FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(started, heartbeat) ? 4 : 0;
            sink ^= FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(heartbeat, now, maxAge) ? 8 : 0;
            sink ^= AiMaintenanceServiceStartPolicy.NormalizeStartValue(raw);
            sink ^= AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(i % 7 - 1) ? 16 : 0;
            sink ^= AiMaintenanceServiceStartPolicy.BlockReason(i % 7 - 1, i % 3)?.Length ?? 0;
        }
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        _sink ^= sink;
        return (ms, bytes);
    }

    private static void CheckOverflowFallback(Func<bool> native, Func<bool> managed)
    {
        ExpectOverflow(managed);
        ExpectOverflow(native);
    }

    private static void ExpectOverflow(Func<bool> policy)
    {
        try { policy(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Overflow did not preserve managed exception.");
    }

    private static void Check<T>(Func<T> native, Func<T> managed)
    {
        T expected = managed();
        T actual = native();
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Mismatch: expected={expected}, actual={actual}.");
    }

    private static DateTime RandomDate(Random random) =>
        new(random.NextInt64(0, MaxDateTicks + 1), DateTimeKind.Utc);

    private static TimeSpan RandomTimeSpan(Random random) =>
        new(random.NextInt64(long.MinValue, long.MaxValue));

    private static object? RandomRawStart(Random random) => random.Next(6) switch
    {
        0 => null,
        1 => random.Next(-3, 8),
        2 => (long)random.Next(-3, 8),
        3 => random.Next(-3, 8).ToString(),
        4 => (double)random.Next(-3, 8),
        _ => random.Next(2) == 1
    };

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(x => x).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
'@

Add-Type -TypeDefinition ($stub + "`n" + $sources + "`n" + $harness) -Language CSharp
[FanWatchdogServiceStartProbe]::Run($Scenarios, $Rounds, $Repeats)
