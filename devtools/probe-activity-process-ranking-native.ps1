param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 20000,
    [int]$Repeats = 5
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static bool ProbeLibraryAvailable = true;
        internal static int ProbeVersion = 0x000D4A00;
        private static bool _available = true;
        internal static bool IsAvailable => ProbeAvailable && ProbeLibraryAvailable && _available;
        internal static int Version => ProbeVersion;
        internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? ProbeProcesses;
        internal static Action? ProbeBeforeSnapshot;

        internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>?
            TryGetTopWorkingSetSnapshot()
        {
            ProbeBeforeSnapshot?.Invoke();
            return ProbeProcesses;
        }
    }

    public static class LogService
    {
        public static void Info(string category, string message) { }
    }
}
'@

$service = Get-Content -LiteralPath (Join-Path $root 'src\SpankyhoOptimizer\Services\ActivityProcessSnapshotService.cs') -Raw
$ffi = Get-Content -LiteralPath (Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.ActivityProcessRanking.cs') -Raw
$harness = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

public static class ActivityRankingProbe
{
    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_rank_activity_processes", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_raw_rank(
        IntPtr candidates, nuint candidateLength, IntPtr output, nuint outputCapacity);

    private delegate ActivityProcessEntry[] RankList(IReadOnlyList<ActivityProcessEntry> entries);
    private delegate ActivityProcessEntry[] RankEnumerable(IEnumerable<ActivityProcessEntry> entries);
    private delegate ActivityProcessEntry[] CaptureSnapshot();

    private static readonly MethodInfo ManagedRank = typeof(ActivityProcessSnapshotService).GetMethod(
        "RankManaged", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly MethodInfo ManagedStream = typeof(ActivityProcessSnapshotService).GetMethod(
        "RankManagedStream", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly MethodInfo Capture = typeof(ActivityProcessSnapshotService).GetMethod(
        "Capture", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly FieldInfo CachedSnapshot = typeof(ActivityProcessSnapshotService).GetField(
        "_cached", BindingFlags.Static | BindingFlags.NonPublic)!;

    public static string Run(int scenarios, int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.ActivityProcessRankingAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}");
        if (Marshal.SizeOf<RustNativeCore.ActivityProcessRankCandidate>() != 16)
            throw new InvalidOperationException("Candidate ABI size is not 16 bytes.");
        RustNativeCore.ProbeVersion = abi;

        var managedRank = (RankList)Delegate.CreateDelegate(typeof(RankList), ManagedRank);
        var managedStream = (RankEnumerable)Delegate.CreateDelegate(typeof(RankEnumerable), ManagedStream);
        var capture = (CaptureSnapshot)Delegate.CreateDelegate(typeof(CaptureSnapshot), Capture);
        var random = new Random(0x5A17);
        long rows = 0;
        int boundary = 0;

        ActivityProcessEntry[] Check(ActivityProcessEntry[] entries)
        {
            rows += entries.Length;
            RustNativeCore.ProbeAvailable = false;
            ActivityProcessEntry[] expected = managedRank(entries);
            ActivityProcessEntry[] expectedStream = managedStream(entries);
            RustNativeCore.ProbeAvailable = true;
            ActivityProcessEntry[] actual = ActivityProcessSnapshotService.Rank(entries);
            ActivityProcessEntry[] actualStream = ActivityProcessSnapshotService.RankStream(entries);
            if (!expected.SequenceEqual(actual) || !expectedStream.SequenceEqual(actualStream))
                throw new InvalidOperationException(
                    $"Ranking parity mismatch at rows={entries.Length}: " +
                    $"managed=[{string.Join(',', expected.Select(x => x.Id))}] " +
                    $"native=[{string.Join(',', actual.Select(x => x.Id))}]");
            return actual;
        }

        Check(Array.Empty<ActivityProcessEntry>()); boundary++;
        Check(Enumerable.Range(1, 64).Select(i => new ActivityProcessEntry("Zero", 0, i)).ToArray()); boundary++;
        Check(Enumerable.Range(1, 48).Select(i => new ActivityProcessEntry("Tie", i, 512)).ToArray()); boundary++;
        Check(Enumerable.Range(1, 31).Select(i => new ActivityProcessEntry("Edge", i, i == 31 ? long.MaxValue : long.MinValue)).ToArray()); boundary++;
        Check(Enumerable.Range(1, 97).Select(i => new ActivityProcessEntry(
            i.ToString(), i % 9 == 0 ? 0 : i, (i * 173L + (i >> 3) * 11) % 8192)).ToArray()); boundary++;
        var synthetic = new ActivityProcessEntry[2048];
        for (int i = 0; i < synthetic.Length; i++)
            synthetic[i] = new ActivityProcessEntry("Synthetic" + (i % 41), i + 1,
                (i * 173L + (i >> 3) * 11) % 8192);
        Check(synthetic); boundary++;

        for (int scenario = 0; scenario < scenarios; scenario++)
        {
            int count = random.Next(0, 257);
            var entries = new ActivityProcessEntry[count];
            for (int i = 0; i < count; i++)
            {
                int id = random.Next(0, 9) == 0 ? 0 : random.Next(1, int.MaxValue);
                long mb = random.Next(0, 5) == 0
                    ? random.NextInt64(-4096, 4097)
                    : random.NextInt64(0, 1L << 32);
                if ((scenario & 63) == 0 && (i & 15) == 0)
                    mb = (i & 1) == 0 ? long.MinValue : long.MaxValue;
                entries[i] = new ActivityProcessEntry($"P{scenario}-{i}", id, mb);
            }
            Check(entries);
        }

        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(managedRank, synthetic);
        var live = Enumerable.Range(1, 30).Select(i => new ActivityProcessEntry(
            $"Live{i}", i, (i * 97L) % 2048)).ToArray();
        RustNativeCore.ProbeProcesses = live.Select(x => (
            x.Name, x.Id, x.Mb * 1048576L + 12345)).ToList();
        CacheSmoke();
        var managedSamples = new List<(double Ms, long Bytes)>();
        var nativeSamples = new List<(double Ms, long Bytes)>();
        for (int repeat = 0; repeat < repeats; repeat++)
        {
            RustNativeCore.ProbeAvailable = false;
            managedSamples.Add(Measure(capture, rounds));
            RustNativeCore.ProbeAvailable = true;
            nativeSamples.Add(Measure(capture, rounds));
        }
        double managedMs = Median(managedSamples.Select(x => x.Ms));
        double nativeMs = Median(nativeSamples.Select(x => x.Ms));
        long managedBytes = (long)Median(managedSamples.Select(x => (double)x.Bytes));
        long nativeBytes = (long)Median(nativeSamples.Select(x => (double)x.Bytes));
        return FormattableString.Invariant($$"""ACTIVITY_PROCESS_RANKING_NATIVE_OK abi=0x{{abi:X8}} candidateBytes=16 scenarios={{scenarios}} rows={{rows}} diffs=0 boundary={{boundary}} rawGuards={{rawGuards}} fallbacks={{fallbacks}} capture30ManagedMedianMs={{managedMs:F3}} capture30NativeMedianMs={{nativeMs:F3}} ratio={{nativeMs / managedMs:F2}} managedAllocB={{managedBytes}} nativeAllocB={{nativeBytes}}""");
    }

    private static int RawGuards()
    {
        var candidates = new[]
        {
            new RustNativeCore.ActivityProcessRankCandidate(10, 1),
            new RustNativeCore.ActivityProcessRankCandidate(20, 2)
        };
        var output = new int[2];
        GCHandle candidateHandle = GCHandle.Alloc(candidates, GCHandleType.Pinned);
        GCHandle outputHandle = GCHandle.Alloc(output, GCHandleType.Pinned);
        try
        {
            IntPtr candidatePointer = candidateHandle.AddrOfPinnedObject();
            IntPtr outputPointer = outputHandle.AddrOfPinnedObject();
            int guards = 0;
            if (probe_raw_rank(IntPtr.Zero, 0, IntPtr.Zero, 0) != 0) throw new InvalidOperationException("Empty raw input failed.");
            guards++;
            if (probe_raw_rank(IntPtr.Zero, 1, outputPointer, 2) != -1) throw new InvalidOperationException("Null candidate guard failed.");
            guards++;
            if (probe_raw_rank(candidatePointer, 2, IntPtr.Zero, 2) != -1) throw new InvalidOperationException("Null output guard failed.");
            guards++;
            if (probe_raw_rank(candidatePointer, 2, outputPointer, 0) != -1) throw new InvalidOperationException("Zero output capacity guard failed.");
            guards++;
            if (probe_raw_rank(candidatePointer, 2, outputPointer, 1) != -1) throw new InvalidOperationException("Small output capacity guard failed.");
            guards++;
            if (probe_raw_rank(IntPtr.Add(candidatePointer, 1), 2, outputPointer, 2) != -1) throw new InvalidOperationException("Candidate alignment guard failed.");
            guards++;
            if (probe_raw_rank(candidatePointer, 2, IntPtr.Add(outputPointer, 1), 2) != -1) throw new InvalidOperationException("Output alignment guard failed.");
            guards++;
            int count = probe_raw_rank(candidatePointer, 2, outputPointer, 2);
            if (count != 2 || output[0] != 1 || output[1] != 0) throw new InvalidOperationException("Raw ranking result failed.");
            guards++;
            return guards;
        }
        finally
        {
            outputHandle.Free();
            candidateHandle.Free();
        }
    }

    private static int Fallbacks(RankList managedRank, ActivityProcessEntry[] entries)
    {
        int fallbacks = 0;
        RustNativeCore.ProbeVersion = RustNativeCore.ActivityProcessRankingAbi - 1;
        if (!managedRank(entries).SequenceEqual(ActivityProcessSnapshotService.Rank(entries)))
            throw new InvalidOperationException("Old ABI fallback differs.");
        fallbacks++;
        RustNativeCore.ProbeVersion = probe_native_version();
        RustNativeCore.ProbeLibraryAvailable = false;
        if (!managedRank(entries).SequenceEqual(ActivityProcessSnapshotService.Rank(entries)))
            throw new InvalidOperationException("Unavailable native fallback differs.");
        fallbacks++;
        RustNativeCore.ProbeLibraryAvailable = true;
        return fallbacks;
    }

    private static void CacheSmoke() => CacheSmokeAsync().GetAwaiter().GetResult();

    private static async Task CacheSmokeAsync()
    {
        ActivityProcessSnapshotService.Invalidate();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<ActivityProcessEntry[]>? first = null;
        Task<ActivityProcessEntry[]>? second = null;
        try
        {
            RustNativeCore.ProbeBeforeSnapshot = () =>
            {
                started.Set();
                release.Wait();
            };
            first = ActivityProcessSnapshotService.GetAsync();
            if (!started.Wait(TimeSpan.FromSeconds(5)))
                throw new InvalidOperationException("Activity snapshot smoke did not start.");
            second = ActivityProcessSnapshotService.GetAsync();
        }
        finally
        {
            release.Set();
            RustNativeCore.ProbeBeforeSnapshot = null;
        }
        if (first is null || second is null)
            throw new InvalidOperationException("Activity snapshot smoke did not create both requests.");
        await Task.WhenAll(first, second).ConfigureAwait(false);
        if (!SpinWait.SpinUntil(() => CachedSnapshot.GetValue(null) is not null, TimeSpan.FromSeconds(5)))
            throw new InvalidOperationException("Activity snapshot cache was not published.");
        bool sameFlightResult = ReferenceEquals(first.Result, second.Result);
        ActivityProcessEntry[] cached = await ActivityProcessSnapshotService.GetAsync().ConfigureAwait(false);
        bool sameCachedResult = ReferenceEquals(first.Result, cached);
        if (!sameFlightResult || !sameCachedResult)
            throw new InvalidOperationException(
                $"Activity snapshot coalescing/cache missed: flight={sameFlightResult} cache={sameCachedResult}.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool honored = false;
        try { _ = await ActivityProcessSnapshotService.GetAsync(cancelled.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { honored = true; }
        if (!honored)
            throw new InvalidOperationException("Activity snapshot cache ignored cancellation.");
        ActivityProcessSnapshotService.Invalidate();
        var refreshed = await ActivityProcessSnapshotService.GetAsync().ConfigureAwait(false);
        if (ReferenceEquals(first.Result, refreshed) || refreshed.Length > RustNativeCore.ActivityProcessRankingTopCount)
            throw new InvalidOperationException("Activity explicit refresh returned stale or oversized result.");
    }

    private static (double Ms, long Bytes) Measure(CaptureSnapshot action, int rounds)
    {
        for (int i = 0; i < 16; i++) _ = action();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
        {
            ActivityProcessEntry[] result = action();
            if (result.Length > RustNativeCore.ActivityProcessRankingTopCount)
                throw new InvalidOperationException("Capture exceeded top-30 bound.");
        }
        stopwatch.Stop();
        return (stopwatch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(x => x).ToArray();
        int middle = sorted.Length / 2;
        return (sorted.Length & 1) == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
'@

$usings = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;
'@
$stub = $stub -replace '(?m)^using [^;]+;\r?\n', ''
$ffi = $ffi -replace '(?m)^using [^;]+;\r?\n', ''
$service = $service -replace '(?m)^using [^;]+;\r?\n', ''
$harness = $harness -replace '(?m)^using [^;]+;\r?\n', ''
$ffi = $ffi.Replace('namespace SpankyhoOptimizer.Services;', 'namespace SpankyhoOptimizer.Services {') + "`n}"
$service = $service.Replace('namespace SpankyhoOptimizer.Services;', 'namespace SpankyhoOptimizer.Services {') + "`n}"
$source = $usings + "`n" + $stub + "`n" + $ffi + "`n" + $service + "`n" + $harness
$source = $source.Replace('__NATIVE_PATH__', $nativePath)
Add-Type -TypeDefinition $source -Language CSharp
$result = [ActivityRankingProbe]::Run($Scenarios, $Rounds, $Repeats)
Write-Output $result
