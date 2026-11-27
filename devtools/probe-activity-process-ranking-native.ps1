param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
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

namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal const int ActivityProcessSnapshotTopCount = 30;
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
$harness = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

public static class ActivityProcessSnapshotProbe
{
    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_get_process_snapshot_utf8", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint probe_process_snapshot([Out] byte[]? buffer, nuint capacity, int mode);

    private delegate ActivityProcessEntry[] CaptureSnapshot();

    private static readonly MethodInfo Capture = typeof(ActivityProcessSnapshotService).GetMethod(
        "Capture", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly FieldInfo CachedSnapshot = typeof(ActivityProcessSnapshotService).GetField(
        "_cached", BindingFlags.Static | BindingFlags.NonPublic)!;

    public static string Run(int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi <= 0)
            throw new InvalidOperationException($"Native ABI is unavailable: 0x{abi:X8}");
        var capture = (CaptureSnapshot)Delegate.CreateDelegate(typeof(CaptureSnapshot), Capture);
        int liveRows = ValidateLiveSnapshot();
        int mappingRows = ValidateCaptureMapping(capture);
        CacheSmoke();
        if (!CaptureOld().SequenceEqual(capture()))
            throw new InvalidOperationException("Direct native top-30 capture differs from stable managed ranking.");
        var oldSamples = new List<(double Ms, long Bytes)>();
        var directSamples = new List<(double Ms, long Bytes)>();
        for (int repeat = 0; repeat < repeats; repeat++)
        {
            if ((repeat & 1) == 0)
            {
                oldSamples.Add(Measure(CaptureOld, rounds));
                directSamples.Add(Measure(capture, rounds));
            }
            else
            {
                directSamples.Add(Measure(capture, rounds));
                oldSamples.Add(Measure(CaptureOld, rounds));
            }
        }
        double oldMs = Median(oldSamples.Select(x => x.Ms));
        double directMs = Median(directSamples.Select(x => x.Ms));
        long oldBytes = (long)Median(oldSamples.Select(x => (double)x.Bytes));
        long directBytes = (long)Median(directSamples.Select(x => (double)x.Bytes));
        return FormattableString.Invariant($"ACTIVITY_PROCESS_SNAPSHOT_NATIVE_OK abi=0x{abi:X8} liveRows={liveRows} mappingRows={mappingRows} diffs=0 cache=true cancelled=true invalidated=true capture30OldRankMedianMs={oldMs:F3} capture30DirectMedianMs={directMs:F3} ratio={directMs / oldMs:F2} oldRankAllocB={oldBytes} directAllocB={directBytes}");
    }

    private static int ValidateLiveSnapshot()
    {
        string text = ReadSnapshot(4);
        if (text.Length == 0 || text[^1] != '\n')
            throw new InvalidOperationException("Native top-30 snapshot is empty or unterminated.");
        var rows = new List<ActivityProcessEntry>(RustNativeCore.ActivityProcessSnapshotTopCount);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                !ulong.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out ulong cpuTicks) || cpuTicks != 0)
                throw new InvalidOperationException($"Native top-30 row is invalid: {line}");
            rows.Add(new ActivityProcessEntry(fields[0], id, workingSet / 1048576));
        }
        if (rows.Count == 0 || rows.Count > RustNativeCore.ActivityProcessSnapshotTopCount)
            throw new InvalidOperationException($"Native top-30 row count is invalid: {rows.Count}.");
        for (int i = 1; i < rows.Count; i++)
            if (rows[i].Mb > rows[i - 1].Mb)
                throw new InvalidOperationException("Native top-30 rows are not in descending working-set order.");
        if (rows.Select(x => x.Id).Distinct().Count() != rows.Count)
            throw new InvalidOperationException("Native top-30 snapshot contains duplicate process ids.");
        return rows.Count;
    }

    private static int ValidateCaptureMapping(CaptureSnapshot capture)
    {
        var data = Enumerable.Range(1, 48).Select(i => new ActivityProcessEntry(
            $"P{i}", i, (i * 173L + (i >> 3) * 11) % 8192)).ToArray();
        ActivityProcessEntry[] expected = data.OrderByDescending(x => x.Mb).Take(30).ToArray();
        RustNativeCore.ProbeProcesses = expected.Select(x => (
            x.Name, x.Id, x.Mb * 1048576L + 12345)).ToList();
        if (!capture().SequenceEqual(expected))
            throw new InvalidOperationException("Direct top-30 capture changed stable order or MB conversion.");
        RustNativeCore.ProbeProcesses = Array.Empty<(string Name, int Id, long WorkingSetBytes)>();
        if (capture().Length != 0)
            throw new InvalidOperationException("Empty native snapshot did not map to an empty Activity snapshot.");
        RustNativeCore.ProbeProcesses = expected.Select(x => (
            x.Name, x.Id, x.Mb * 1048576L + 12345)).ToList();
        return expected.Length;
    }

    private static string ReadSnapshot(int mode)
    {
        const int maxBytes = 16 * 1024 * 1024;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            nint sized = probe_process_snapshot(null, 0, mode);
            if (sized >= 0 || sized < -maxBytes)
                throw new InvalidOperationException($"Native snapshot sizing failed: {sized}.");
            int capacity = checked((int)(-sized));
            if (capacity == 0)
                throw new InvalidOperationException("Native snapshot sizing returned an empty buffer.");
            var buffer = new byte[capacity];
            nint written = probe_process_snapshot(buffer, (nuint)buffer.Length, mode);
            if (written > 0 && written <= buffer.Length)
                return Encoding.UTF8.GetString(buffer, 0, (int)written);
            if (written == 0)
                throw new InvalidOperationException("Native snapshot returned no verdict.");
        }
        throw new InvalidOperationException("Native snapshot sizing did not stabilize.");
    }

    private static ActivityProcessEntry[] CaptureOld()
    {
        var native = RustNativeCore.ProbeProcesses ??
            throw new InvalidOperationException("Probe process snapshot is unavailable.");
        return native.OrderByDescending(x => x.WorkingSetBytes / 1048576)
            .Take(RustNativeCore.ActivityProcessSnapshotTopCount)
            .Select(x => new ActivityProcessEntry(x.Name, x.Id, x.WorkingSetBytes / 1048576))
            .ToArray();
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
        if (ReferenceEquals(first.Result, refreshed) || refreshed.Length > RustNativeCore.ActivityProcessSnapshotTopCount)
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
            if (result.Length > RustNativeCore.ActivityProcessSnapshotTopCount)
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
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;
'@
$stub = $stub -replace '(?m)^using [^;]+;\r?\n', ''
$service = $service -replace '(?m)^using [^;]+;\r?\n', ''
$harness = $harness -replace '(?m)^using [^;]+;\r?\n', ''
$service = $service.Replace('namespace SpankyhoOptimizer.Services;', 'namespace SpankyhoOptimizer.Services {') + "`n}"
$source = $usings + "`n" + $stub + "`n" + $service + "`n" + $harness
$source = $source.Replace('__NATIVE_PATH__', $nativePath)
Add-Type -TypeDefinition $source -Language CSharp
$result = [ActivityProcessSnapshotProbe]::Run($Rounds, $Repeats)
Write-Output $result
