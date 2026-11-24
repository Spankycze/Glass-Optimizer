param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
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
    public sealed record AiSystemRuntimeItemState
    {
        public string Kind { get; init; } = string.Empty;
        public bool Managed { get; init; }
        public bool Sleeping { get; init; }
        public DateTime? ObservationSinceUtc { get; init; }
        public DateTime? DriverObservationLastUtc { get; init; }
        public string PendingMutation { get; init; } = string.Empty;
    }

    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5100;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiMaintenanceSchedulingPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiMaintenanceScheduling.cs'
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

public static class AiMaintenanceSchedulingProbe
{
    private static readonly string[] ReferenceKinds = { "service", "task", "driver" };
    private static int _comparisons;
    private static int _boundaries;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_active_observation", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_active_observation(uint flags, double cpuLoadPercent);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_discovery_cadence", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_discovery_cadence(uint flags, long usualTicks, long readOnlyTicks, out long selectedTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_discovery_cadence", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_discovery_cadence_null(uint flags, long usualTicks, long readOnlyTicks, IntPtr selectedTicks);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scope_decision", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_scope_decision(uint flags);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_next_cycle", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_next_cycle(int cycle);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_kind_index", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_kind_index(int cycle, int offset);

    public static string Run(int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiMaintenanceSchedulingAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int activeScenarios = ActiveScenarios();
        int cadenceScenarios = CadenceScenarios();
        int scopeScenarios = ScopeScenarios();
        int rotationScenarios = RotationScenarios();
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
        return FormattableString.Invariant($"AI_MAINTENANCE_SCHEDULING_NATIVE_OK abi=0x{abi:X8} activeScenarios={activeScenarios} cadenceScenarios={cadenceScenarios} scopeScenarios={scopeScenarios} rotationScenarios={rotationScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int ActiveScenarios()
    {
        double[] cpuValues =
        {
            double.NaN, double.NegativeInfinity, double.PositiveInfinity,
            double.MinValue, -1.0, -double.Epsilon, 0.0, double.Epsilon,
            Math.BitDecrement(8.0), 8.0, Math.BitIncrement(8.0),
            Math.BitDecrement(20.0), 20.0, Math.BitIncrement(20.0),
            Math.BitDecrement(50.0), 50.0, Math.BitIncrement(50.0),
            Math.BitDecrement(70.0), 70.0, Math.BitIncrement(70.0),
            Math.BitDecrement(100.0), 100.0, Math.BitIncrement(100.0), double.MaxValue
        };
        int scenarios = 0;
        for (uint flags = 0; flags <= 0x0f; flags++)
        {
            bool aiEnabled = (flags & 1) != 0;
            bool telemetryComparable = (flags & 2) != 0;
            bool gameActive = (flags & 4) != 0;
            bool smoothnessSafe = (flags & 8) != 0;
            foreach (double cpu in cpuValues)
            {
                var expected = WithManaged(() => AiMaintenanceSchedulingPolicy.ManagedActiveObservation(
                    aiEnabled, telemetryComparable, gameActive, cpu, smoothnessSafe));
                var actual = WithNative(() => AiMaintenanceSchedulingPolicy.ActiveObservation(
                    aiEnabled, telemetryComparable, gameActive, cpu, smoothnessSafe));
                Compare(expected, actual, $"active flags={flags} cpu={cpu:R}");
                scenarios++;
            }
        }
        return scenarios;
    }

    private static int CadenceScenarios()
    {
        long[] ticks =
        {
            long.MinValue, -TimeSpan.TicksPerSecond, -1, 0, 1,
            TimeSpan.TicksPerMinute, TimeSpan.MaxValue.Ticks
        };
        int scenarios = 0;
        foreach (bool safe in new[] { false, true })
        {
            foreach (long usual in ticks)
            {
                foreach (long readOnly in ticks)
                {
                    var expected = WithManaged(() => AiMaintenanceSchedulingPolicy.ManagedDiscoveryCadence(
                        safe, TimeSpan.FromTicks(usual), TimeSpan.FromTicks(readOnly)));
                    var actual = WithNative(() => AiMaintenanceSchedulingPolicy.DiscoveryCadence(
                        safe, TimeSpan.FromTicks(usual), TimeSpan.FromTicks(readOnly)));
                    Compare(expected.Ticks, actual.Ticks, $"cadence safe={safe} usual={usual} readOnly={readOnly}");
                    scenarios++;
                }
            }
            foreach (long usual in ticks)
            {
                var expected = WithManaged(() => AiMaintenanceSchedulingPolicy.ManagedDiscoveryCadence(
                    safe, TimeSpan.FromTicks(usual)));
                var actual = WithNative(() => AiMaintenanceSchedulingPolicy.DiscoveryCadence(
                    safe, TimeSpan.FromTicks(usual)));
                Compare(expected.Ticks, actual.Ticks, $"cadence-default safe={safe} usual={usual}");
                scenarios++;
            }
        }
        return scenarios;
    }

    private static int ScopeScenarios()
    {
        int scenarios = 0;
        for (uint flags = 0; flags <= 0x07; flags++)
        {
            bool tracked = (flags & 1) != 0;
            bool due = (flags & 2) != 0;
            bool safe = (flags & 4) != 0;
            var expected = WithManaged(() => AiMaintenanceSchedulingPolicy.ManagedScopeDecision(tracked, due, safe));
            var actual = WithNative(() => AiMaintenanceSchedulingPolicy.ScopeDecision(tracked, due, safe));
            Compare(expected, actual, $"scope flags={flags}");
            scenarios++;
        }
        return scenarios;
    }

    private static int RotationScenarios()
    {
        int[] cycles =
        {
            int.MinValue, int.MinValue + 1, -100_003, -2049, -2048, -7, -3, -2, -1,
            0, 1, 2, 3, 4, 7, 2047, 2048, 100_003, int.MaxValue - 1, int.MaxValue
        };
        int[] offsets =
        {
            int.MinValue, int.MinValue + 1, -1_000_003, -4, -3, -2, -1,
            0, 1, 2, 3, 4, 1_000_003, int.MaxValue - 1, int.MaxValue
        };
        int scenarios = 0;
        foreach (int cycle in cycles)
        {
            Compare(ManagedNextCycle(cycle), WithNative(() => AiMaintenanceSchedulingPolicy.NextCycle(cycle)),
                $"next cycle={cycle}");
            var expectedOrder = new string[ReferenceKinds.Length];
            var actualOrder = WithNative(() => AiMaintenanceSchedulingPolicy.OrderForCycle(cycle));
            for (int offset = 0; offset < expectedOrder.Length; offset++)
                expectedOrder[offset] = ManagedKindAt(cycle, offset);
            Compare(expectedOrder, actualOrder, $"order cycle={cycle}");
            scenarios += 2;
            foreach (int offset in offsets)
            {
                Compare(ManagedKindAt(cycle, offset), WithNative(() => AiMaintenanceSchedulingPolicy.KindAt(cycle, offset)),
                    $"kind cycle={cycle} offset={offset}");
                scenarios++;
            }
        }
        for (int cycle = -2048; cycle <= 2048; cycle++)
        {
            for (int offset = -4; offset <= 4; offset++)
            {
                Compare(ManagedKindAt(cycle, offset), WithNative(() => AiMaintenanceSchedulingPolicy.KindAt(cycle, offset)),
                    $"kind-range cycle={cycle} offset={offset}");
                scenarios++;
            }
        }
        return scenarios;
    }

    private static int Boundaries()
    {
        CheckActive(0, double.NaN, 0, "AI-disabled precedence");
        CheckActive(0x0f, double.NaN, 1, "Non-finite telemetry precedence");
        CheckActive(0x0b, 70.0, 4, "High-load threshold");
        CheckActive(0x0b, 50.0, 7, "Busy threshold");
        CheckActive(0x0b, 20.0, 6, "Active threshold");
        CheckActive(0x0b, 8.0, 5, "Light threshold");
        CheckScope(0x07, 3, "Scope truth table");
        CheckNext(int.MaxValue, int.MinValue, "Cycle wrap");
        CheckKind(int.MinValue, int.MinValue, ManagedKindAt(int.MinValue, int.MinValue), "Negative rotation");
        return _boundaries;
    }

    private static void CheckActive(uint flags, double cpu, int expectedCode, string label)
    {
        _boundaries++;
        int actual = raw_active_observation(flags, cpu);
        Compare(expectedCode, actual, label);
    }

    private static void CheckScope(uint flags, int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_scope_decision(flags), label);
    }

    private static void CheckNext(int cycle, int expected, string label)
    {
        _boundaries++;
        Compare(expected, raw_next_cycle(cycle), label);
    }

    private static void CheckKind(int cycle, int offset, string expected, string label)
    {
        _boundaries++;
        Compare(Array.IndexOf(ReferenceKinds, expected), raw_kind_index(cycle, offset), label);
    }

    private static int RawGuards()
    {
        int count = 0;
        if (raw_active_observation(0x10, 5.0) != -1)
            throw new InvalidOperationException("Unknown active-observation flag accepted."); count++;
        if (raw_active_observation(0xffff, double.NaN) != -1)
            throw new InvalidOperationException("Invalid active-observation mask accepted."); count++;
        if (raw_active_observation(0x00, double.NaN) != 0)
            throw new InvalidOperationException("AI-disabled precedence changed."); count++;
        if (raw_active_observation(0x0f, double.NaN) != 1)
            throw new InvalidOperationException("Non-finite telemetry guard changed."); count++;

        long selected = 12345;
        if (raw_discovery_cadence(0x02, 11, 22, out selected) != 0 || selected != 12345)
            throw new InvalidOperationException("Invalid cadence mask was not fail-closed."); count++;
        if (raw_discovery_cadence_null(0x01, 11, 22, IntPtr.Zero) != 0)
            throw new InvalidOperationException("Null cadence output accepted."); count++;
        if (raw_discovery_cadence(0x01, long.MinValue, long.MaxValue, out selected) != 1 || selected != long.MinValue)
            throw new InvalidOperationException("Full-range cadence ticks were not preserved."); count++;

        if (raw_scope_decision(0x08) != -1)
            throw new InvalidOperationException("Unknown scope flag accepted."); count++;
        if (raw_scope_decision(0x07) != 3)
            throw new InvalidOperationException("Scope truth table changed."); count++;
        if (raw_next_cycle(int.MaxValue) != int.MinValue)
            throw new InvalidOperationException("Cycle overflow is not wrapping."); count++;
        foreach (int cycle in new[] { int.MinValue, -1, 0, 1, int.MaxValue })
        {
            foreach (int offset in new[] { int.MinValue, -4, -1, 0, 1, 4, int.MaxValue })
            {
                if (raw_kind_index(cycle, offset) is < 0 or > 2)
                    throw new InvalidOperationException("Kind index escaped its domain."); count++;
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

        FieldInfo field = typeof(RustNativeCore).GetField("_aiMaintenanceSchedulingAbi",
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
        Compare(AiMaintenanceSchedulingPolicy.ManagedActiveObservation(true, true, false, 23.5, true),
            AiMaintenanceSchedulingPolicy.ActiveObservation(true, true, false, 23.5, true), "unavailable active fallback");
        Compare(AiMaintenanceSchedulingPolicy.ManagedDiscoveryCadence(false, TimeSpan.FromSeconds(30)).Ticks,
            AiMaintenanceSchedulingPolicy.DiscoveryCadence(false, TimeSpan.FromSeconds(30)).Ticks, "unavailable cadence fallback");
        Compare(AiMaintenanceSchedulingPolicy.ManagedScopeDecision(true, false, true),
            AiMaintenanceSchedulingPolicy.ScopeDecision(true, false, true), "unavailable scope fallback");
        Compare(ManagedNextCycle(int.MaxValue), AiMaintenanceSchedulingPolicy.NextCycle(int.MaxValue), "unavailable cycle fallback");
        Compare(ManagedKindAt(int.MinValue, -1), AiMaintenanceSchedulingPolicy.KindAt(int.MinValue, -1), "unavailable kind fallback");
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        RustNativeCore.ProbeAvailable = native;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            int cycle = unchecked(i - 1000);
            double cpu = 8.0 + (i % 6500) / 100.0;
            if (native)
            {
                var observation = AiMaintenanceSchedulingPolicy.ActiveObservation(true, true, false, cpu, true);
                var cadence = AiMaintenanceSchedulingPolicy.DiscoveryCadence(true, TimeSpan.FromSeconds(30));
                var scope = AiMaintenanceSchedulingPolicy.ScopeDecision(true, false, true);
                int next = AiMaintenanceSchedulingPolicy.NextCycle(cycle);
                string kind = AiMaintenanceSchedulingPolicy.KindAt(cycle, 0);
                _sink ^= observation.Allowed ? 1 : 0;
                _sink ^= (int)cadence.Ticks;
                _sink ^= scope.Run ? 1 : 0;
                _sink ^= next;
                _sink ^= kind.Length;
            }
            else
            {
                var observation = AiMaintenanceSchedulingPolicy.ManagedActiveObservation(true, true, false, cpu, true);
                var cadence = AiMaintenanceSchedulingPolicy.ManagedDiscoveryCadence(true, TimeSpan.FromSeconds(30));
                var scope = AiMaintenanceSchedulingPolicy.ManagedScopeDecision(true, false, true);
                int next = ManagedNextCycle(cycle);
                string kind = ManagedKindAt(cycle, 0);
                _sink ^= observation.Allowed ? 1 : 0;
                _sink ^= (int)cadence.Ticks;
                _sink ^= scope.Run ? 1 : 0;
                _sink ^= next;
                _sink ^= kind.Length;
            }
        }
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static int ManagedNextCycle(int cycle) => unchecked(cycle + 1);

    private static string ManagedKindAt(int cycle, int offset)
    {
        int start = (int)(unchecked((uint)cycle) % (uint)ReferenceKinds.Length);
        int delta = offset % ReferenceKinds.Length;
        if (delta < 0) delta += ReferenceKinds.Length;
        int index = start + delta;
        if (index >= ReferenceKinds.Length) index -= ReferenceKinds.Length;
        return ReferenceKinds[index];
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

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Maintenance scheduling mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Compare(string[] expected, string[] actual, string label)
    {
        _comparisons++;
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"Maintenance scheduling mismatch at comparison {_comparisons} ({label}): managed=[{string.Join("|", expected)}], native=[{string.Join("|", actual)}].");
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
[AiMaintenanceSchedulingProbe]::Run($Rounds, $Repeats)
