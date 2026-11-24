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
        internal static int ProbeVersion = 0x000D4D00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public enum ServiceControllerStatus
    {
        Stopped = 1,
        StartPending = 2,
        StopPending = 3,
        Running = 4,
        ContinuePending = 5,
        PausePending = 6,
        Paused = 7
    }

    public sealed record AiSystemRuntimeItemState(
        string Kind,
        bool Managed,
        bool Sleeping,
        int? OriginalServiceStart,
        DateTime? LastChangedUtc);
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiDriverAutomationPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiDriverAutomation.cs'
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

public static class AiDriverAutomationProbe
{
    private const long MaxDateTicks = 3_155_378_975_999_999_999L;
    private static long _comparisons;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_driver_should_release", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_should_release(byte managed, byte sleeping, byte originalIsDemand,
        byte kindIsDriver, byte hasLastChanged, long lastChangedTicks, long nowTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_driver_observation_start", CallingConvention = CallingConvention.Cdecl)]
    private static extern long raw_observation_start(byte hasFirst, long firstTicks, byte firstKind,
        byte hasLast, long lastTicks, byte lastKind, long nowTicks, byte nowKind);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_driver_live_block_code", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_live_block_code(byte discovered, int liveStatus);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_driver_mutation_block_code", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_mutation_block_code(byte installed, byte windowsOwned,
        int serviceType, int currentStart, byte attachedDevice, byte freshQuietEvidence);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_driver_can_restore_attached", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_can_restore_attached(byte managed, byte sleeping,
        byte originalIsDemand, byte kindIsDriver, int currentStart, byte attached);

    public static string Run(int scenarios, int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiDriverAutomationAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int boundary = Boundaries();
        var random = new Random(0xD71A3);
        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            AiSystemRuntimeItemState state = RandomState(random);
            DateTime now = RandomDate(random);
            DateTime? first = RandomNullableDate(random);
            DateTime? last = RandomNullableDate(random);
            int start = RandomInt(random);
            int type = RandomInt(random);
            int status = RandomInt(random);
            bool discovered = random.Next(2) == 1;
            bool attached = random.Next(2) == 1;
            bool installed = random.Next(2) == 1;
            bool windowsOwned = random.Next(2) == 1;
            bool freshQuiet = random.Next(2) == 1;

            Check(() => AiDriverAutomationPolicy.ShouldRelease(state, now));
            Check(() => AiDriverAutomationPolicy.CanRestoreAttachedDevice(state, start, attached));
            Check(() => AiDriverAutomationPolicy.IsEligibleStartType(start));
            Check(() => AiDriverAutomationPolicy.IsEligibleDriverType(type));
            Check(() => AiDriverAutomationPolicy.IneligibleReason(start));
            CheckDate(() => AiDriverAutomationPolicy.ObservationStart(first, last, now));
            Check(() => AiDriverAutomationPolicy.RequiredObservation(start));
            Check(() => AiDriverAutomationPolicy.LiveDriverBlockReason(
                discovered, (ServiceControllerStatus)status));
            Check(() => AiDriverAutomationPolicy.MutationBlockReason(
                installed, windowsOwned, type, start, attached, freshQuiet));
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
        return FormattableString.Invariant($"AI_DRIVER_AUTOMATION_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} comparisons={_comparisons} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int Boundaries()
    {
        DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        var row = new AiSystemRuntimeItemState("driver", true, true, 3, null);
        int count = 0;
        void Bool(Func<bool> policy) { Check(policy); count++; }
        void Text(Func<string?> policy) { Check(policy); count++; }
        void Date(Func<DateTime> policy) { CheckDate(policy); count++; }
        void Span(Func<TimeSpan> policy) { Check(policy); count++; }

        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row, now));
        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row with { LastChangedUtc = now.AddHours(-24) }, now));
        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row with { LastChangedUtc = now.AddHours(-24).AddTicks(1) }, now));
        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row with { LastChangedUtc = now.AddTicks(1) }, now));
        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row with { Managed = false }, now));
        Bool(() => AiDriverAutomationPolicy.ShouldRelease(row with { Kind = "task" }, now));
        Bool(() => AiDriverAutomationPolicy.CanRestoreAttachedDevice(row, 4, true));
        Bool(() => AiDriverAutomationPolicy.CanRestoreAttachedDevice(row, 3, true));
        Bool(() => AiDriverAutomationPolicy.CanRestoreAttachedDevice(row, 4, false));
        Bool(() => AiDriverAutomationPolicy.IsEligibleStartType(3));
        Bool(() => AiDriverAutomationPolicy.IsEligibleStartType(4));
        Bool(() => AiDriverAutomationPolicy.IsEligibleDriverType(1));
        Bool(() => AiDriverAutomationPolicy.IsEligibleDriverType(2));

        DateTime begin = now.AddMinutes(-30);
        DateTime seen = now.AddMinutes(-5);
        Date(() => AiDriverAutomationPolicy.ObservationStart(begin, seen, now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(begin, now.AddMinutes(-10), now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(begin, now.AddMinutes(-10).AddTicks(-1), now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(null, seen, now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(begin, null, now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(now.AddTicks(1), now, now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(begin, now.AddTicks(1), now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(
            DateTime.SpecifyKind(begin, DateTimeKind.Unspecified), seen, now));
        Date(() => AiDriverAutomationPolicy.ObservationStart(
            begin, seen, DateTime.SpecifyKind(now, DateTimeKind.Local)));

        Span(() => AiDriverAutomationPolicy.RequiredObservation(int.MinValue));
        Span(() => AiDriverAutomationPolicy.RequiredObservation(0));
        Span(() => AiDriverAutomationPolicy.RequiredObservation(1800));
        Span(() => AiDriverAutomationPolicy.RequiredObservation(3600));
        Span(() => AiDriverAutomationPolicy.RequiredObservation(int.MaxValue));

        Text(() => AiDriverAutomationPolicy.LiveDriverBlockReason(true, ServiceControllerStatus.Stopped));
        Text(() => AiDriverAutomationPolicy.LiveDriverBlockReason(true, ServiceControllerStatus.Running));
        Text(() => AiDriverAutomationPolicy.LiveDriverBlockReason(false, ServiceControllerStatus.Stopped));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, true, 1, 3, false, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(false, true, 1, 3, false, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, false, 1, 3, false, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, true, 2, 3, false, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, true, 1, 4, false, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, true, 1, 3, true, true));
        Text(() => AiDriverAutomationPolicy.MutationBlockReason(true, true, 1, 3, false, false));
        Text(() => AiDriverAutomationPolicy.IneligibleReason(0));
        Text(() => AiDriverAutomationPolicy.IneligibleReason(1));
        Text(() => AiDriverAutomationPolicy.IneligibleReason(2));
        Text(() => AiDriverAutomationPolicy.IneligibleReason(4));
        Text(() => AiDriverAutomationPolicy.IneligibleReason(99));
        return count;
    }

    private static int RawGuards()
    {
        int count = 0;
        if (raw_should_release(2, 1, 1, 1, 0, 0, 1) != -1)
            throw new InvalidOperationException("Invalid release flag accepted."); count++;
        if (raw_should_release(1, 1, 1, 1, 1, -1, 1) != -1)
            throw new InvalidOperationException("Negative release timestamp accepted."); count++;
        if (raw_observation_start(2, 0, 0, 0, 0, 0, 1, 1) != -1)
            throw new InvalidOperationException("Invalid observation presence accepted."); count++;
        if (raw_observation_start(1, 0, 9, 1, 0, 1, 1, 1) != -1)
            throw new InvalidOperationException("Invalid observation kind accepted."); count++;
        if (raw_observation_start(1, 0, 1, 1, 0, 1, 1, 9) != -1)
            throw new InvalidOperationException("Invalid current observation kind accepted."); count++;
        if (raw_observation_start(1, -1, 1, 1, 0, 1, 1, 1) != -1)
            throw new InvalidOperationException("Negative observation timestamp accepted."); count++;
        if (raw_live_block_code(2, 1) != -1)
            throw new InvalidOperationException("Invalid live discovery flag accepted."); count++;
        if (raw_mutation_block_code(2, 1, 1, 3, 0, 1) != -1)
            throw new InvalidOperationException("Invalid mutation flag accepted."); count++;
        if (raw_can_restore_attached(2, 1, 1, 1, 4, 1) != -1)
            throw new InvalidOperationException("Invalid restore flag accepted."); count++;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try
        {
            if (!AiDriverAutomationPolicy.IsEligibleStartType(3) ||
                AiDriverAutomationPolicy.RequiredObservation(180) != TimeSpan.FromMinutes(30))
                throw new InvalidOperationException("Unavailable-core fallback failed.");
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiDriverAutomationAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try
        {
            if (!AiDriverAutomationPolicy.IsEligibleStartType(3))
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
            PropertyInfo available = typeof(RustNativeCore).GetProperty("AiDriverAutomationAvailable",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            if ((bool)available.GetValue(null)! || !AiDriverAutomationPolicy.IsEligibleStartType(3))
                throw new InvalidOperationException("Disabled-feature fallback failed.");
            count++;
        }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static AiSystemRuntimeItemState RandomState(Random random)
    {
        string?[] kinds = { "driver", "DRIVER", "Driver", "task", "service", "", null };
        string kind = kinds[random.Next(kinds.Length)]!;
        int?[] starts = { null, int.MinValue, -1, 0, 1, 2, 3, 4, 5, int.MaxValue };
        return new AiSystemRuntimeItemState(
            kind,
            random.Next(2) == 1,
            random.Next(2) == 1,
            starts[random.Next(starts.Length)],
            RandomNullableDate(random));
    }

    private static int RandomInt(Random random) => random.Next(0, 10) switch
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
        _ => random.Next(-1000, 1001)
    };

    private static DateTime RandomDate(Random random) =>
        new(random.NextInt64(0, MaxDateTicks - 100_000_000), (DateTimeKind)random.Next(0, 3));

    private static DateTime? RandomNullableDate(Random random) =>
        random.Next(0, 5) == 0 ? null : RandomDate(random);

    private static void Check<T>(Func<T> policy)
    {
        T expected = WithManaged(policy);
        T actual = WithNative(policy);
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Driver policy mismatch at comparison {_comparisons}: managed={expected}, native={actual}.");
    }

    private static void CheckDate(Func<DateTime> policy)
    {
        DateTime expected = WithManaged(policy);
        DateTime actual = WithNative(policy);
        _comparisons++;
        if (expected.Ticks != actual.Ticks || expected.Kind != actual.Kind)
            throw new InvalidOperationException($"Observation start mismatch at comparison {_comparisons}: managed={expected:O}, native={actual:O}.");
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
        DateTime begin = now.AddMinutes(-30);
        DateTime seen = now.AddMinutes(-5);
        var row = new AiSystemRuntimeItemState("driver", true, true, 3, now.AddHours(-25));
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            _sink ^= AiDriverAutomationPolicy.ShouldRelease(row, now) ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.CanRestoreAttachedDevice(row, 4, true) ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.IsEligibleStartType(3) ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.IsEligibleDriverType(1) ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.ObservationStart(begin, seen, now).Ticks.GetHashCode();
            _sink ^= AiDriverAutomationPolicy.RequiredObservation(2700).Ticks.GetHashCode();
            _sink ^= AiDriverAutomationPolicy.LiveDriverBlockReason(true, ServiceControllerStatus.Stopped) is null ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.MutationBlockReason(true, true, 1, 3, false, true) is null ? 1 : 0;
            _sink ^= AiDriverAutomationPolicy.IneligibleReason(3).GetHashCode();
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
[AiDriverAutomationProbe]::Run($Scenarios, $Rounds, $Repeats)
