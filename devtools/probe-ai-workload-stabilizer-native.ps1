param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 2048,
    [int]$Steps = 96,
    [int]$Rounds = 200000,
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
        internal static int ProbeVersion = 0x000D4C00;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$enumText = [regex]::Match(
    (Get-Content -LiteralPath (Join-Path $root 'src\SpankyhoOptimizer\Services\AiWorkloadContextPolicy.cs') -Raw),
    'public enum AiWorkloadClass\s*\{[^}]*\}')
if (-not $enumText.Success) { throw 'AiWorkloadClass enum not found.' }
$sources = @(
    "namespace SpankyhoOptimizer.Services`n{`n$($enumText.Value)`n}`n"
) + ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\AiWorkloadStabilizer.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiWorkloadStabilizer.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
})
$sources = $sources -join "`n"

$harness = @'
public static class AiWorkloadStabilizerProbe
{
    private const long MaxDateTicks = 3_155_378_975_999_999_999L;
    private static readonly FieldInfo StableField = Field("_stable");
    private static readonly FieldInfo CandidateField = Field("_candidate");
    private static readonly FieldInfo VotesField = Field("_votes");
    private static readonly FieldInfo LastField = Field("_lastObservedCpuSampleUtc");
    private static readonly FieldInfo NativeField = Field("_native");
    private static long _comparisons;
    private static long _stateFields;
    private static int _sink;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProbeSnapshot
    {
        internal int Stable;
        internal int Candidate;
        internal int Votes;
        internal long LastObservedCpuSampleTicks;
    }

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_workload_stabilizer_create", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr raw_create();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_workload_stabilizer_destroy", CallingConvention = CallingConvention.Cdecl)]
    private static extern void raw_destroy(IntPtr handle);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_workload_stabilizer_update", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_update(IntPtr handle, int observed, IntPtr output);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_workload_stabilizer_update_distinct", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_update_distinct(IntPtr handle, int observed, long ticks, IntPtr output);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_workload_stabilizer_reset", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_reset(IntPtr handle);

    public static string Run(int scenarios, int steps, int rounds, int repeats)
    {
        string[] names = Enum.GetNames<AiWorkloadClass>();
        if (!names.SequenceEqual(new[] { "Unknown", "Idle", "Background", "Interactive", "Game" }))
            throw new InvalidOperationException("AiWorkloadClass ABI mapping changed.");
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiWorkloadStabilizerAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int boundary = Boundaries();
        var random = new Random(0x57AB1);
        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            var (native, managed) = NewPair();
            long cursor = random.NextInt64(1, MaxDateTicks - 2_000_000_000);
            try
            {
                for (int step = 0; step < steps; step++)
                {
                    int operation = random.Next(0, 12);
                    AiWorkloadClass observed = (AiWorkloadClass)random.Next(0, 5);
                    if (operation == 0)
                    {
                        native.ResetEvidence();
                        managed.ResetEvidence();
                        Compare(native, managed);
                    }
                    else if (operation is 1 or 2)
                    {
                        AiWorkloadClass expected = managed.Update(observed);
                        AiWorkloadClass actual = native.Update(observed);
                        Compare(native, managed, expected, actual);
                    }
                    else
                    {
                        long ticks = NextTicks(random, cursor);
                        if (ticks != 0)
                            cursor = ticks;
                        DateTime sample = new DateTime(ticks, RandomKind(random));
                        AiWorkloadClass expected = managed.UpdateDistinct(observed, sample);
                        AiWorkloadClass actual = native.UpdateDistinct(observed, sample);
                        Compare(native, managed, expected, actual);
                    }
                }
            }
            finally
            {
                DisposePair(native, managed);
            }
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
        return FormattableString.Invariant($"AI_WORKLOAD_STABILIZER_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} steps={steps} comparisons={_comparisons} stateFields={_stateFields} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int Boundaries()
    {
        var (native, managed) = NewPair();
        int count = 0;
        try
        {
            DateTime now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Game, default), native.UpdateDistinct(AiWorkloadClass.Game, default)); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Background, now), native.UpdateDistinct(AiWorkloadClass.Background, now)); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Game, now.AddTicks(1)), native.UpdateDistinct(AiWorkloadClass.Game, now.AddTicks(1))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Interactive, now.AddTicks(1)), native.UpdateDistinct(AiWorkloadClass.Interactive, now.AddTicks(1))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Interactive, now.AddTicks(2)), native.UpdateDistinct(AiWorkloadClass.Interactive, now.AddTicks(2))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(3)), native.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(3))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(3)), native.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(3))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(4)), native.UpdateDistinct(AiWorkloadClass.Idle, now.AddTicks(4))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Idle, now.AddSeconds(-60).AddTicks(1)), native.UpdateDistinct(AiWorkloadClass.Idle, now.AddSeconds(-60).AddTicks(1))); count++;
            Compare(native, managed, managed.UpdateDistinct(AiWorkloadClass.Idle, now.AddSeconds(-60)), native.UpdateDistinct(AiWorkloadClass.Idle, now.AddSeconds(-60))); count++;
            native.ResetEvidence(); managed.ResetEvidence(); Compare(native, managed); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Unknown), native.Update(AiWorkloadClass.Unknown)); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Background), native.Update(AiWorkloadClass.Background)); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Idle), native.Update(AiWorkloadClass.Idle)); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Idle), native.Update(AiWorkloadClass.Idle)); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Idle), native.Update(AiWorkloadClass.Idle)); count++;
            return count;
        }
        finally
        {
            DisposePair(native, managed);
        }
    }

    private static int RawGuards()
    {
        int count = 0;
        raw_destroy(IntPtr.Zero); count++;
        IntPtr handle = raw_create();
        IntPtr output = Marshal.AllocHGlobal(32);
        try
        {
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Raw create returned null.");
            if (Marshal.SizeOf<ProbeSnapshot>() != 24) throw new InvalidOperationException("Snapshot ABI size is not 24.");
            if (raw_update(IntPtr.Zero, 4, output) != 0) throw new InvalidOperationException("Null update handle accepted."); count++;
            if (raw_update(handle, 4, IntPtr.Zero) != 0) throw new InvalidOperationException("Null update output accepted."); count++;
            if (raw_update(IntPtr.Add(handle, 1), 4, output) != 0) throw new InvalidOperationException("Misaligned update handle accepted."); count++;
            if (raw_update(handle, 4, IntPtr.Add(output, 1)) != 0) throw new InvalidOperationException("Misaligned update output accepted."); count++;
            Marshal.WriteInt32(output, 77);
            if (raw_update(handle, 99, output) != 0 || Marshal.ReadInt32(output) != 77)
                throw new InvalidOperationException("Invalid workload mutated state or output."); count++;
            if (raw_update_distinct(handle, 4, -1, output) != 0) throw new InvalidOperationException("Negative timestamp accepted."); count++;
            if (raw_reset(IntPtr.Zero) != 0) throw new InvalidOperationException("Null reset handle accepted."); count++;
            if (raw_reset(IntPtr.Add(handle, 1)) != 0) throw new InvalidOperationException("Misaligned reset handle accepted."); count++;
            if (raw_update(handle, 4, output) != 1) throw new InvalidOperationException("Valid Game update rejected.");
            ProbeSnapshot snapshot = Marshal.PtrToStructure<ProbeSnapshot>(output);
            if (snapshot.Stable != 4 || snapshot.Candidate != 4 || snapshot.Votes != 0)
                throw new InvalidOperationException("Game snapshot inaccurate."); count++;
            if (raw_update_distinct(handle, 3, 10, output) != 1) throw new InvalidOperationException("Valid distinct update rejected.");
            snapshot = Marshal.PtrToStructure<ProbeSnapshot>(output);
            if (snapshot.Stable != 4 || snapshot.Candidate != 3 || snapshot.Votes != 1 || snapshot.LastObservedCpuSampleTicks != 10)
                throw new InvalidOperationException("Distinct snapshot inaccurate."); count++;
            if (raw_reset(handle) != 1) throw new InvalidOperationException("Valid reset rejected.");
            if (raw_update(handle, 2, output) != 1) throw new InvalidOperationException("Post-reset update rejected.");
            snapshot = Marshal.PtrToStructure<ProbeSnapshot>(output);
            if (snapshot.Stable != 2 || snapshot.Candidate != 2 || snapshot.Votes != 0 || snapshot.LastObservedCpuSampleTicks != 0)
                throw new InvalidOperationException("Post-reset snapshot inaccurate."); count++;
            return count;
        }
        finally
        {
            Marshal.FreeHGlobal(output);
            raw_destroy(handle);
        }
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        AiWorkloadStabilizer unavailable;
        try { unavailable = new AiWorkloadStabilizer(); }
        finally { RustNativeCore.ProbeAvailable = true; }
        if (HasNative(unavailable)) throw new InvalidOperationException("Unavailable native core did not fall back.");
        if (unavailable.Update(AiWorkloadClass.Background) != AiWorkloadClass.Background)
            throw new InvalidOperationException("Unavailable fallback lost initial workload."); count++;

        var (native, managed) = NewPair();
        try
        {
            native.Update(AiWorkloadClass.Background); managed.Update(AiWorkloadClass.Background);
            native.Update(AiWorkloadClass.Game); managed.Update(AiWorkloadClass.Game);
            Compare(native, managed, managed.Update((AiWorkloadClass)99), native.Update((AiWorkloadClass)99));
            if (HasNative(native)) throw new InvalidOperationException("Invalid native verdict did not select fallback."); count++;
            Compare(native, managed, managed.Update(AiWorkloadClass.Interactive), native.Update(AiWorkloadClass.Interactive));
            Compare(native, managed, managed.Update(AiWorkloadClass.Interactive), native.Update(AiWorkloadClass.Interactive));
        }
        finally { DisposePair(native, managed); }

        FieldInfo abiField = typeof(RustNativeCore).GetField("_aiWorkloadStabilizerAbi", BindingFlags.NonPublic | BindingFlags.Static)!;
        abiField.SetValue(null, -1);
        RustNativeCore.ProbeVersion = RustNativeCore.AiWorkloadStabilizerAbi - 1;
        try
        {
            var oldCore = new AiWorkloadStabilizer();
            if (HasNative(oldCore)) throw new InvalidOperationException("Old native ABI did not fall back.");
            if (oldCore.Update(AiWorkloadClass.Idle) != AiWorkloadClass.Idle)
                throw new InvalidOperationException("Old-core fallback lost initial workload."); count++;
        }
        finally
        {
            RustNativeCore.ProbeVersion = abi;
            abiField.SetValue(null, -1);
        }
        return count;
    }

    private static (AiWorkloadStabilizer Native, AiWorkloadStabilizer Managed) NewPair()
    {
        RustNativeCore.ProbeAvailable = false;
        AiWorkloadStabilizer managed;
        try { managed = new AiWorkloadStabilizer(); }
        finally { RustNativeCore.ProbeAvailable = true; }
        var native = new AiWorkloadStabilizer();
        if (!HasNative(native)) throw new InvalidOperationException("Native stabilizer handle was not created.");
        return (native, managed);
    }

    private static void Compare(AiWorkloadStabilizer native, AiWorkloadStabilizer managed,
        AiWorkloadClass expected, AiWorkloadClass actual)
    {
        _comparisons++;
        if (expected != actual)
            throw new InvalidOperationException($"Workload mismatch at comparison {_comparisons}: managed={expected}, native={actual}.");
        Compare(native, managed);
    }

    private static void Compare(AiWorkloadStabilizer native, AiWorkloadStabilizer managed)
    {
        _comparisons++;
        int stable = (int)managed.Stable;
        int candidate = (int)CandidateField.GetValue(managed)!;
        int votes = (int)VotesField.GetValue(managed)!;
        long ticks = ((DateTime)LastField.GetValue(managed)!).Ticks;
        if (stable != (int)native.Stable || stable != (int)StableField.GetValue(native)! ||
            candidate != (int)CandidateField.GetValue(native)! ||
            votes != (int)VotesField.GetValue(native)! ||
            ticks != ((DateTime)LastField.GetValue(native)!).Ticks)
            throw new InvalidOperationException($"State mismatch at comparison {_comparisons}: managed=({stable},{candidate},{votes},{ticks}), native=({native.Stable},{CandidateField.GetValue(native)},{VotesField.GetValue(native)},{((DateTime)LastField.GetValue(native)!).Ticks}).");
        _stateFields += 4;
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool useNative)
    {
        RustNativeCore.ProbeAvailable = useNative;
        AiWorkloadStabilizer stabilizer;
        try { stabilizer = new AiWorkloadStabilizer(); }
        finally { RustNativeCore.ProbeAvailable = true; }
        try
        {
            for (int i = 0; i < 10000; i++)
                _sink ^= (int)stabilizer.UpdateDistinct((AiWorkloadClass)(i % 5), new DateTime(i + 1));
            stabilizer.ResetEvidence();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < rounds; i++)
                _sink ^= (int)stabilizer.UpdateDistinct((AiWorkloadClass)(i % 5), new DateTime(i + 1));
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            return (elapsed, bytes);
        }
        finally
        {
            ((IDisposable?)NativeField.GetValue(stabilizer))?.Dispose();
        }
    }

    private static long NextTicks(Random random, long cursor) => random.Next(0, 12) switch
    {
        0 => 0,
        1 => cursor,
        2 => Math.Max(0, cursor - 1),
        3 => Math.Max(0, cursor - 599_999_999),
        4 => Math.Max(0, cursor - 600_000_000),
        5 => Math.Max(0, cursor - random.NextInt64(1, 2_000_000_000)),
        6 => Math.Min(MaxDateTicks, cursor + 1),
        7 => Math.Min(MaxDateTicks, cursor + random.NextInt64(1, 500_000_000)),
        8 => random.NextInt64(0, MaxDateTicks),
        9 => MaxDateTicks,
        10 => random.NextInt64(0, 10_000),
        _ => Math.Max(0, cursor - random.NextInt64(1, 60_000_000))
    };

    private static DateTimeKind RandomKind(Random random) => (DateTimeKind)random.Next(0, 3);

    private static bool HasNative(AiWorkloadStabilizer stabilizer) => NativeField.GetValue(stabilizer) is not null;

    private static void DisposePair(AiWorkloadStabilizer native, AiWorkloadStabilizer managed)
    {
        ((IDisposable?)NativeField.GetValue(native))?.Dispose();
        NativeField.SetValue(native, null);
        ((IDisposable?)NativeField.GetValue(managed))?.Dispose();
        NativeField.SetValue(managed, null);
    }

    private static FieldInfo Field(string name) =>
        typeof(AiWorkloadStabilizer).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"Missing field: {name}.");

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(x => x).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
'@
$preamble = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Services;
'@
Add-Type -TypeDefinition ($preamble + "`n" + $stub + "`n" + $sources + "`n" + $harness)
[AiWorkloadStabilizerProbe]::Run($Scenarios, $Steps, $Rounds, $Repeats)
