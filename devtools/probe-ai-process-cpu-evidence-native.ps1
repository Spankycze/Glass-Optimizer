param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 3000,
    [int]$HistoryRounds = 40,
    [int]$AdaptiveHistoryRounds = 24,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$policyPath = Join-Path $root 'src\SpankyhoOptimizer\Services\AiProcessCpuEvidencePolicy.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.AiProcessCpuEvidence.cs'
$historyPath = Join-Path $root 'src\SpankyhoOptimizer\Services\ProcessSamplingHistory.cs'
$adaptiveHistoryPath = Join-Path $root 'src\SpankyhoOptimizer\Services\AdaptiveProcessCpuHistory.cs'
$source = @'
#nullable enable
using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        private const string DllName = @"__NATIVE_PATH__";
        private static bool _available = true;
        internal static bool ForceManaged;
        internal static bool IsAvailable => !ForceManaged && _available;
        internal static uint Version => spanky_native_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint spanky_native_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern nint spanky_get_process_snapshot_utf8(
            IntPtr buffer, nuint capacity, int includeCounters);

        private static int _processCpuSnapshotHint = 128 * 1024;

        private static bool TryReadUtf8Snapshot(
            Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
        {
            payload = Array.Empty<byte>();
            nint capacity = hintBytes;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (capacity <= 0 || capacity > maxBytes) return false;
                nint buffer = Marshal.AllocHGlobal((int)capacity);
                try
                {
                    nint written = read(buffer, (nuint)capacity);
                    if (written < -1)
                    {
                        long needed = -written;
                        if (needed > maxBytes) return false;
                        if (needed > hintBytes) hintBytes = (int)needed;
                        capacity = (nint)needed;
                        continue;
                    }
                    if (written < 0) return false;
                    payload = new byte[(int)written];
                    if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                    return true;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            return false;
        }

        internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes,
            ulong CpuTicks, int ThreadCount, bool WorkingSetReadable, bool CpuReadable)>?
            TryGetProcessCpuSnapshot(bool includeThreadCounts = true)
        {
            if (!IsAvailable) return null;
            try
            {
                int mode = includeThreadCounts ? 3 : 6;
                if (!TryReadUtf8Snapshot((buffer, capacity) =>
                        spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                        ref _processCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                    return null;
                var result = new List<(string, int, long, ulong, int, bool, bool)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n',
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], out int id) || id <= 0 ||
                        !long.TryParse(fields[2], out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], out ulong cpuTicks) ||
                        !int.TryParse(fields[4], out int threadCount) || threadCount < 0 ||
                        !uint.TryParse(fields[5], out uint status) || (status & ~3u) != 0)
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks, threadCount,
                        (status & 1) != 0, (status & 2) != 0));
                }
                return result;
            }
            catch (EntryPointNotFoundException) { return null; }
            catch (DllNotFoundException) { _available = false; return null; }
            catch (BadImageFormatException) { _available = false; return null; }
            catch (OverflowException) { return null; }
        }

        internal static void SetProcessHistoryManagedForProbe(bool managed)
        {
            if (managed)
            {
                _processCpuHistoryAbi = 0;
                _adaptiveProcessCpuHistoryAbi = 0;
            }
            else
            {
                if (_processCpuHistoryAbi == 0) _processCpuHistoryAbi = 1;
                if (_adaptiveProcessCpuHistoryAbi == 0) _adaptiveProcessCpuHistoryAbi = 1;
            }
        }

        internal static int CommitProcessCpuHistoryRaw(
            ProcessCpuHistoryHandle handle, ulong preparationId, byte[] retained,
            int retainedLength, int rowCount) =>
            spanky_process_cpu_history_commit(
                handle, preparationId, retained, retainedLength, rowCount);
    }
}
'@

$source = $source.Replace('__NATIVE_PATH__', $NativePath.Replace('"', '""'))
foreach ($path in @($nativeFacadePath, $policyPath, $historyPath, $adaptiveHistoryPath))
{
    $body = Get-Content -LiteralPath $path -Raw
    $body = [regex]::Replace($body, '(?m)^using [^\r\n]+;\r?\n', '')
    $body = $body.Replace('namespace SpankyhoOptimizer.Services;', '')
    $source += "`nnamespace SpankyhoOptimizer.Services`n{`n" + $body + "`n}`n"
}

$source += @'

namespace SpankyhoOptimizer.Services
{
    internal readonly record struct CounterCase(
        bool Readable, bool PreviousSeen, long PreviousTicks, long CurrentTicks,
        double WindowSeconds, int LogicalProcessors);

    internal readonly record struct CoverageCase(
        int ComparableCount, int ProcessCount, bool ForegroundComparable);

    internal readonly record struct PercentCase(
        int Instances, bool CounterComparable, double ConsumedCpuSeconds,
        double WindowSeconds, int LogicalProcessors);

    internal readonly record struct Verdict(
        bool Counter, bool Coverage, bool ForegroundCoverage, double? Percent);

    internal sealed record SnapshotProcess(int Id, string Name, ulong CpuTicks, bool CpuReadable);

    internal sealed record ScanInput(
        CounterCase[] Counters, PercentCase[] PercentCases, CoverageCase Coverage,
        int ProcessCount, int ComparableCount, double WindowSeconds);

    public static class AiProcessCpuEvidenceProbe
    {
        private static readonly string[] TrackedNames =
        {
            "OneDrive", "Dropbox", "SearchIndexer", "SearchProtocolHost",
            "SearchFilterHost", "qbittorrent"
        };

        private static readonly double[] Windows =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity,
            -1.0, 0.0, -0.0, 0.25, 4.0, 15.0, 60.0, 1e-300, double.MaxValue
        };

        private static readonly double[] Consumed =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity,
            -1.0, -0.0, 0.0, 0.000001, 0.000125, 0.005, 0.015, 0.025,
            0.125, 0.5, 1.0, 4.0, 15.0, 60.0, 64.0, 1000.0, double.MaxValue,
            double.Epsilon, 1.005, 1.015, 2.675, 99.995
        };

        public static uint Abi()
        {
            uint abi = RustNativeCore.Version;
            if (abi < 0x000D5F00)
                throw new InvalidOperationException($"Native ABI 0x{abi:X8} is below 0x000D5F00.");
            RustNativeCore.ForceManaged = false;
            using var history = RustNativeCore.CreateProcessCpuHistory() ??
                throw new InvalidOperationException("Native process CPU history handle is unavailable.");
            using var adaptiveHistory = RustNativeCore.CreateAdaptiveProcessCpuHistory() ??
                throw new InvalidOperationException("Native adaptive process CPU history handle is unavailable.");
            if (!RustNativeCore.TryReadAdaptiveProcessCpuSnapshot(
                    adaptiveHistory, false, false, 0, out var adaptiveRows, out _) ||
                adaptiveRows is null)
                throw new InvalidOperationException("Native adaptive process CPU snapshot is unavailable.");
            if (!RustNativeCore.TryAiProcessCpuHasComparableCounter(
                    true, true, TimeSpan.Zero, TimeSpan.Zero, 1.0, 1, out _) ||
                !RustNativeCore.TryAiProcessCpuHasRepresentativeCoverage(8, 8, out _) ||
                !RustNativeCore.TryAiProcessCpuHasRepresentativeForegroundCoverage(8, 8, true, out _) ||
                !RustNativeCore.TryAiProcessCpuPercent(1, true, 0.0, 1.0, 1, out double? percent) ||
                percent != 0.0)
                throw new InvalidOperationException("Native process CPU evidence exports are not wired.");
            return abi;
        }

        public static string Verify(int scenarios, int rounds, int historyRounds,
            int adaptiveHistoryRounds)
        {
            if (scenarios < 1 || rounds < 1 || historyRounds < 1 || adaptiveHistoryRounds < 1)
                throw new ArgumentOutOfRangeException(nameof(scenarios));
            int diffs = 0;
            long countersCompared = 0;
            long coverageCompared = 0;
            long percentsCompared = 0;
            Random random = new(17110);

            foreach (CounterCase test in CounterCases(random, scenarios))
            {
                Verdict managed = Run(test, default, default, false);
                Verdict native = Run(test, default, default, true);
                countersCompared++;
                if (managed.Counter != native.Counter && diffs++ < 8)
                    Console.WriteLine($"PROCESS_CPU_COUNTER_DIFF readable={test.Readable} previousSeen={test.PreviousSeen} previous={test.PreviousTicks} current={test.CurrentTicks} window={test.WindowSeconds:R} logical={test.LogicalProcessors} managed={managed.Counter} native={native.Counter}");
            }

            foreach (CoverageCase test in CoverageCases(random, scenarios))
            {
                Verdict managed = Run(default, test, default, false);
                Verdict native = Run(default, test, default, true);
                coverageCompared++;
                if ((managed.Coverage != native.Coverage || managed.ForegroundCoverage != native.ForegroundCoverage) && diffs++ < 8)
                    Console.WriteLine($"PROCESS_CPU_COVERAGE_DIFF comparable={test.ComparableCount} total={test.ProcessCount} foreground={test.ForegroundComparable} managed={managed.Coverage}/{managed.ForegroundCoverage} native={native.Coverage}/{native.ForegroundCoverage}");
            }

            foreach (PercentCase test in PercentCases(random, scenarios))
            {
                Verdict managed = Run(default, default, test, false);
                Verdict native = Run(default, default, test, true);
                percentsCompared++;
                if (!Same(managed.Percent, native.Percent) && diffs++ < 8)
                    Console.WriteLine($"PROCESS_CPU_PERCENT_DIFF instances={test.Instances} comparable={test.CounterComparable} consumed={test.ConsumedCpuSeconds:R} window={test.WindowSeconds:R} logical={test.LogicalProcessors} managed={Format(managed.Percent)} native={Format(native.Percent)}");
            }

            ScanInput input = RealisticScanInput();
            RunScan(input, false);
            RunScan(input, true);
            var managedTimes = new List<double>();
            var nativeTimes = new List<double>();
            long managedBytes = 0;
            long nativeBytes = 0;
            long checksum = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                if ((repeat & 1) == 0)
                {
                    (double managedMs, long managedAllocated) = Measure(input, rounds, false);
                    managedTimes.Add(managedMs);
                    managedBytes = managedAllocated;
                    (double nativeMs, long nativeAllocated) = Measure(input, rounds, true);
                    nativeTimes.Add(nativeMs);
                    nativeBytes = nativeAllocated;
                }
                else
                {
                    (double nativeMs, long nativeAllocated) = Measure(input, rounds, true);
                    nativeTimes.Add(nativeMs);
                    nativeBytes = nativeAllocated;
                    (double managedMs, long managedAllocated) = Measure(input, rounds, false);
                    managedTimes.Add(managedMs);
                    managedBytes = managedAllocated;
                }
                checksum += RunScan(input, true);
            }
            managedTimes.Sort();
            nativeTimes.Sort();
            (long historyCompared, int historyProcesses) = VerifyHistory();
            var historyPerf = MeasureHistoryPair(historyRounds);
            (long adaptiveCompared, int adaptiveProcesses) = VerifyAdaptiveHistory();
            var adaptivePerf = MeasureAdaptiveHistoryPair(adaptiveHistoryRounds);
            return $"scenarios={scenarios} countersCompared={countersCompared} coverageCompared={coverageCompared} percentsCompared={percentsCompared} diffs={diffs} processes={input.ProcessCount} comparable={input.ComparableCount} percentCalls={input.PercentCases.Length} rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={checksum} historyCompared={historyCompared} historyProcesses={historyProcesses} historyRounds={historyRounds} historyManagedMs={historyPerf.ManagedMs:F3} historyNativeMs={historyPerf.NativeMs:F3} historyManagedBytes={historyPerf.ManagedBytes} historyNativeBytes={historyPerf.NativeBytes} historyBenchmarkProcesses={historyPerf.Processes} adaptiveCompared={adaptiveCompared} adaptiveProcesses={adaptiveProcesses} adaptiveHistoryRounds={adaptiveHistoryRounds} adaptiveManagedMs={adaptivePerf.ManagedMs:F3} adaptiveNativeMs={adaptivePerf.NativeMs:F3} adaptiveManagedBytes={adaptivePerf.ManagedBytes} adaptiveNativeBytes={adaptivePerf.NativeBytes} adaptiveBenchmarkProcesses={adaptivePerf.Processes}";
        }

        private static (long Compared, int Processes) VerifyHistory()
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            using var history = new ProcessSamplingHistory();
            var oracle = new Dictionary<int, (string Name, long Ticks)>();
            long compared = 0;
            int processes = 0;
            for (int pass = 0; pass < 8; pass++)
            {
                var rows = history.BeginSnapshot() ??
                    throw new InvalidOperationException("Native process CPU history snapshot is unavailable.");
                if (rows.Count == 0)
                    throw new InvalidOperationException("Native process CPU history snapshot is empty.");
                processes = Math.Max(processes, rows.Count);
                bool abandonPrepare = pass == 3;
                var updates = new Dictionary<int, (string Name, long Ticks)>();
                foreach (var row in rows)
                {
                    long expected = -1;
                    if (row.CpuReadable && oracle.TryGetValue(row.Id, out var previous) &&
                        string.Equals(previous.Name, row.Name, StringComparison.OrdinalIgnoreCase))
                        expected = previous.Ticks;
                    if (row.PreviousCpuTicks != expected)
                        throw new InvalidOperationException(
                            $"PROCESS_CPU_HISTORY_DIFF pass={pass} index={row.Index} pid={row.Id} name={row.Name} expected={expected} native={row.PreviousCpuTicks}");
                    compared++;
                    if (!row.CpuReadable || row.Index % 3 == 0)
                        continue;
                    history.Record(row);
                    if (!abandonPrepare)
                    {
                        long ticks = checked((long)Math.Min(row.CpuTicks, (ulong)long.MaxValue));
                        updates[row.Id] = (row.Name, ticks);
                    }
                }
                if (abandonPrepare)
                    continue;
                foreach (var update in updates)
                    oracle[update.Key] = update.Value;
                if (!history.Commit())
                    throw new InvalidOperationException("Native process CPU history commit failed.");
            }

            using var guard = RustNativeCore.CreateProcessCpuHistory() ??
                throw new InvalidOperationException("Native process CPU history guard handle is unavailable.");
            if (!RustNativeCore.TryReadProcessCpuHistorySnapshot(guard, out var guardRows, out ulong guardId) || guardRows is null)
                throw new InvalidOperationException("Native process CPU history guard prepare failed.");
            byte[] guardMask = new byte[(guardRows.Count + 7) / 8];
            if (RustNativeCore.CommitProcessCpuHistoryRaw(guard, guardId - 1, guardMask, guardMask.Length, guardRows.Count) != 0 ||
                RustNativeCore.CommitProcessCpuHistoryRaw(guard, guardId, new byte[guardMask.Length + 1], guardMask.Length + 1, guardRows.Count) != 0 ||
                RustNativeCore.TryCommitProcessCpuHistory(guard, guardId, new byte[guardMask.Length + 1], guardRows.Count))
                throw new InvalidOperationException("Native process CPU history accepted a stale generation or invalid mask.");
            if (!RustNativeCore.TryReadProcessCpuHistorySnapshot(guard, out var afterRejected, out ulong afterRejectedId) || afterRejected is null)
                throw new InvalidOperationException("Native process CPU history retry prepare failed.");
            foreach (var row in afterRejected)
            {
                if (row.CpuReadable && row.PreviousCpuTicks != -1)
                    throw new InvalidOperationException("Rejected process CPU history commit changed previous samples.");
            }
            byte[] emptyMask = new byte[(afterRejected.Count + 7) / 8];
            if (RustNativeCore.CommitProcessCpuHistoryRaw(guard, afterRejectedId, emptyMask, emptyMask.Length, afterRejected.Count) != 1)
                throw new InvalidOperationException("Native process CPU history empty-mask commit failed.");

            RustNativeCore.SetProcessHistoryManagedForProbe(true);
            using var fallback = new ProcessSamplingHistory();
            if (fallback.IsNative)
                throw new InvalidOperationException("Old-ABI process CPU history fallback stayed native.");
            var first = fallback.BeginSnapshot() ??
                throw new InvalidOperationException("Managed process CPU history fallback snapshot is unavailable.");
            foreach (var row in first)
            {
                if (row.CpuReadable)
                    fallback.Record(row);
            }
            if (!fallback.Commit())
                throw new InvalidOperationException("Managed process CPU history fallback commit failed.");
            var second = fallback.BeginSnapshot() ??
                throw new InvalidOperationException("Managed process CPU history fallback second snapshot is unavailable.");
            int fallbackPrevious = 0;
            foreach (var row in second)
            {
                if (row.CpuReadable && fallback.TryGetPrevious(row, out _))
                    fallbackPrevious++;
            }
            if (fallbackPrevious == 0)
                throw new InvalidOperationException("Managed process CPU history fallback retained no stable process.");
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            return (compared, processes);
        }

        private static (long Compared, int Processes) VerifyAdaptiveHistory()
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            using var history = new AdaptiveProcessCpuHistory();
            var oracle = new Dictionary<int, (string Name, long Ticks)>();
            long compared = 0;
            int processes = 0;
            for (int pass = 0; pass < 9; pass++)
            {
                bool comparable = pass != 0;
                bool refresh = pass == 2 || pass == 7;
                int foregroundPid = pass == 3 ? Environment.ProcessId : 0;
                var rows = history.BeginSnapshot(comparable, refresh, foregroundPid) ??
                    throw new InvalidOperationException("Native adaptive process CPU snapshot is unavailable.");
                if (rows.Count == 0)
                    throw new InvalidOperationException("Native adaptive process CPU snapshot is empty.");
                if (!history.IsNative)
                    throw new InvalidOperationException("Adaptive process CPU history stayed managed.");
                processes = Math.Max(processes, rows.Count);
                if (pass == 5)
                {
                    history.Reset();
                    oracle.Clear();
                    continue;
                }
                bool abandonPrepare = pass == 4;
                var updates = new Dictionary<int, (string Name, long Ticks)>();
                foreach (var row in rows)
                {
                    (string Name, long Ticks) previous = default;
                    bool previouslySeen = comparable && oracle.TryGetValue(row.Id, out previous);
                    long expectedPrevious = previouslySeen ? previous.Ticks : -1;
                    bool cpuKnown = row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue;
                    bool expectedReuse = cpuKnown && !refresh && row.Id != foregroundPid &&
                        previouslySeen && !string.IsNullOrEmpty(previous.Name) &&
                        row.CpuTicks >= (ulong)previous.Ticks;
                    if (row.PreviousCpuTicks != expectedPrevious ||
                        row.NameReused != expectedReuse ||
                        (expectedReuse && row.Name != previous.Name))
                        throw new InvalidOperationException(
                            $"ADAPTIVE_PROCESS_CPU_HISTORY_DIFF pass={pass} index={row.Index} pid={row.Id} expectedPrevious={expectedPrevious} nativePrevious={row.PreviousCpuTicks} expectedReuse={expectedReuse} nativeReuse={row.NameReused}");
                    if (row.Id == Environment.ProcessId && row.ThreadCount <= 0)
                        throw new InvalidOperationException("Adaptive process CPU snapshot omitted thread counts.");
                    compared++;
                    if (!cpuKnown || row.Index % 3 == 0)
                        continue;
                    history.Record(row);
                    if (!abandonPrepare)
                        updates[row.Id] = (row.Name, checked((long)row.CpuTicks));
                }
                if (abandonPrepare)
                    continue;
                oracle = updates;
                if (!history.Commit())
                    throw new InvalidOperationException("Native adaptive process CPU history commit failed.");
            }

            RustNativeCore.SetProcessHistoryManagedForProbe(true);
            using var fallback = new AdaptiveProcessCpuHistory();
            if (fallback.IsNative)
                throw new InvalidOperationException("Old-ABI adaptive process CPU history stayed native.");
            var first = fallback.BeginSnapshot(false, false, 0) ??
                throw new InvalidOperationException("Managed adaptive process CPU history snapshot is unavailable.");
            foreach (var row in first)
            {
                if (row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue)
                    fallback.Record(row);
            }
            if (!fallback.Commit())
                throw new InvalidOperationException("Managed adaptive process CPU history commit failed.");
            var second = fallback.BeginSnapshot(true, false, 0) ??
                throw new InvalidOperationException("Managed adaptive process CPU history second snapshot is unavailable.");
            int fallbackPrevious = 0;
            foreach (var row in second)
            {
                if (row.PreviousCpuTicks >= 0)
                    fallbackPrevious++;
            }
            if (fallbackPrevious == 0)
                throw new InvalidOperationException("Managed adaptive process CPU history retained no stable process.");
            fallback.Reset();
            var afterReset = fallback.BeginSnapshot(true, false, 0) ??
                throw new InvalidOperationException("Managed adaptive process CPU history reset snapshot is unavailable.");
            foreach (var row in afterReset)
            {
                if (row.PreviousCpuTicks != -1 || row.NameReused)
                    throw new InvalidOperationException("Managed adaptive process CPU history reset retained stale state.");
            }
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            return (compared, processes);
        }

        private sealed class LegacyAdaptiveProcessCpuHistory
        {
            private readonly record struct NamedCpuTime(TimeSpan Cpu, string ProcessName);
            private Dictionary<int, NamedCpuTime> _previous = new(384);
            private Dictionary<int, NamedCpuTime> _next = new(384);

            internal void BeginCycle() => _next.Clear();

            internal bool TryGetPrevious(int pid, out AdaptiveProcessCpuSample previous)
            {
                bool found = _previous.TryGetValue(pid, out var sample);
                previous = found ? new AdaptiveProcessCpuSample(sample.Cpu, sample.ProcessName) : default;
                return found;
            }

            internal void Remember(int pid, TimeSpan cpu, string name) =>
                _next[pid] = new NamedCpuTime(cpu, name);

            internal void EndCycle() => (_previous, _next) = (_next, _previous);
        }

        private static (double ManagedMs, long ManagedBytes, double NativeMs,
            long NativeBytes, int Processes) MeasureAdaptiveHistoryPair(int rounds)
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            using var nativeHistory = new AdaptiveProcessCpuHistory();
            var legacyHistory = new LegacyAdaptiveProcessCpuHistory();
            for (int i = 0; i < 3; i++)
            {
                RunNativeAdaptiveCycle(nativeHistory, i != 0, false, 0);
                RunLegacyAdaptiveCycle(legacyHistory, i != 0, false, 0);
            }
            if (!nativeHistory.IsNative)
                throw new InvalidOperationException("Adaptive benchmark selected the managed native wrapper.");
            var managedSamples = new List<double>();
            var nativeSamples = new List<double>();
            long managedBytes = 0;
            long nativeBytes = 0;
            int processes = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                if ((repeat & 1) == 0)
                {
                    var managed = MeasureLegacyAdaptiveOne(legacyHistory, rounds);
                    managedSamples.Add(managed.Ms);
                    managedBytes = managed.Bytes;
                    processes = Math.Max(processes, managed.Processes);
                    var native = MeasureNativeAdaptiveOne(nativeHistory, rounds);
                    nativeSamples.Add(native.Ms);
                    nativeBytes = native.Bytes;
                    processes = Math.Max(processes, native.Processes);
                }
                else
                {
                    var native = MeasureNativeAdaptiveOne(nativeHistory, rounds);
                    nativeSamples.Add(native.Ms);
                    nativeBytes = native.Bytes;
                    processes = Math.Max(processes, native.Processes);
                    var managed = MeasureLegacyAdaptiveOne(legacyHistory, rounds);
                    managedSamples.Add(managed.Ms);
                    managedBytes = managed.Bytes;
                    processes = Math.Max(processes, managed.Processes);
                }
            }
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            managedSamples.Sort();
            nativeSamples.Sort();
            return (managedSamples[2], managedBytes, nativeSamples[2], nativeBytes, processes);
        }

        private static (double Ms, long Bytes, int Processes) MeasureNativeAdaptiveOne(
            AdaptiveProcessCpuHistory history, int rounds)
        {
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            int processes = 0;
            for (int round = 0; round < rounds; round++)
            {
                (long cycleChecksum, int cycleProcesses) = RunNativeAdaptiveCycle(
                    history, true, (round & 3) == 0, 0);
                checksum += cycleChecksum;
                processes = Math.Max(processes, cycleProcesses);
            }
            sw.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, allocated, processes);
        }

        private static (double Ms, long Bytes, int Processes) MeasureLegacyAdaptiveOne(
            LegacyAdaptiveProcessCpuHistory history, int rounds)
        {
            RustNativeCore.SetProcessHistoryManagedForProbe(true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            int processes = 0;
            for (int round = 0; round < rounds; round++)
            {
                (long cycleChecksum, int cycleProcesses) = RunLegacyAdaptiveCycle(
                    history, true, (round & 3) == 0, 0);
                checksum += cycleChecksum;
                processes = Math.Max(processes, cycleProcesses);
            }
            sw.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, allocated, processes);
        }

        private static (long Checksum, int Processes) RunNativeAdaptiveCycle(
            AdaptiveProcessCpuHistory history, bool comparable, bool refresh, int foregroundPid)
        {
            var rows = history.BeginSnapshot(comparable, refresh, foregroundPid) ??
                throw new InvalidOperationException("Adaptive native benchmark snapshot is unavailable.");
            long checksum = 0;
            foreach (var row in rows)
            {
                if (row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue)
                    history.Record(row);
                checksum = unchecked(checksum * 31 + row.Id);
                checksum = unchecked(checksum * 31 + row.PreviousCpuTicks);
                checksum = unchecked(checksum * 31 + row.Name.GetHashCode(StringComparison.Ordinal));
                checksum = unchecked(checksum * 31 + (row.NameReused ? 1 : 0));
                checksum = unchecked(checksum * 31 + row.WorkingSetBytes);
                checksum = unchecked(checksum * 31 + row.ThreadCount);
            }
            if (!history.Commit())
                throw new InvalidOperationException("Adaptive native benchmark commit failed.");
            return (checksum, rows.Count);
        }

        private static (long Checksum, int Processes) RunLegacyAdaptiveCycle(
            LegacyAdaptiveProcessCpuHistory history, bool comparable, bool refresh, int foregroundPid)
        {
            var snapshot = RustNativeCore.TryGetProcessCpuSnapshot() ??
                throw new InvalidOperationException("Adaptive legacy benchmark snapshot is unavailable.");
            history.BeginCycle();
            long checksum = 0;
            foreach (var process in snapshot)
            {
                AdaptiveProcessCpuSample previous = default;
                bool previouslySeen = comparable && history.TryGetPrevious(process.Id, out previous);
                bool reuseName = process.Id != foregroundPid && previouslySeen &&
                    !refresh && !string.IsNullOrEmpty(previous.Name);
                string name = reuseName ? previous.Name : process.Name;
                bool cpuKnown = process.CpuReadable && process.CpuTicks <= (ulong)long.MaxValue;
                TimeSpan cpu = cpuKnown ? TimeSpan.FromTicks((long)process.CpuTicks) : default;
                if (!cpuKnown && reuseName)
                {
                    name = process.Name;
                    reuseName = false;
                }
                if (cpuKnown && reuseName && cpu < previous.Cpu)
                {
                    name = process.Name;
                    reuseName = false;
                }
                if (cpuKnown)
                    history.Remember(process.Id, cpu, name);
                checksum = unchecked(checksum * 31 + process.Id);
                checksum = unchecked(checksum * 31 + (previouslySeen ? previous.Cpu.Ticks : -1));
                checksum = unchecked(checksum * 31 + name.GetHashCode(StringComparison.Ordinal));
                checksum = unchecked(checksum * 31 + (reuseName ? 1 : 0));
                checksum = unchecked(checksum * 31 + process.WorkingSetBytes);
                checksum = unchecked(checksum * 31 + process.ThreadCount);
            }
            history.EndCycle();
            return (checksum, snapshot.Count);
        }

        private static (double ManagedMs, long ManagedBytes, double NativeMs,
            long NativeBytes, int Processes) MeasureHistoryPair(int rounds)
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            using var nativeHistory = new ProcessSamplingHistory();
            PrimeHistory(nativeHistory, true);
            RustNativeCore.SetProcessHistoryManagedForProbe(true);
            using var managedHistory = new ProcessSamplingHistory();
            PrimeHistory(managedHistory, false);
            var managedSamples = new List<double>();
            var nativeSamples = new List<double>();
            long managedBytes = 0;
            long nativeBytes = 0;
            int processes = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                if ((repeat & 1) == 0)
                {
                    var managed = MeasureHistoryOne(managedHistory, false, rounds);
                    managedSamples.Add(managed.Ms);
                    managedBytes = managed.Bytes;
                    processes = Math.Max(processes, managed.Processes);
                    var native = MeasureHistoryOne(nativeHistory, true, rounds);
                    nativeSamples.Add(native.Ms);
                    nativeBytes = native.Bytes;
                    processes = Math.Max(processes, native.Processes);
                }
                else
                {
                    var native = MeasureHistoryOne(nativeHistory, true, rounds);
                    nativeSamples.Add(native.Ms);
                    nativeBytes = native.Bytes;
                    processes = Math.Max(processes, native.Processes);
                    var managed = MeasureHistoryOne(managedHistory, false, rounds);
                    managedSamples.Add(managed.Ms);
                    managedBytes = managed.Bytes;
                    processes = Math.Max(processes, managed.Processes);
                }
            }
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            managedSamples.Sort();
            nativeSamples.Sort();
            return (managedSamples[2], managedBytes, nativeSamples[2], nativeBytes, processes);
        }

        private static (double Ms, long Bytes, int Processes) MeasureHistoryOne(
            ProcessSamplingHistory history, bool native, int rounds)
        {
            RustNativeCore.SetProcessHistoryManagedForProbe(!native);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            int processes = 0;
            for (int round = 0; round < rounds; round++)
            {
                var rows = history.BeginSnapshot() ??
                    throw new InvalidOperationException("Process CPU history benchmark snapshot is unavailable.");
                processes = Math.Max(processes, rows.Count);
                foreach (var row in rows)
                {
                    history.TryGetPrevious(row, out _);
                    if (row.CpuReadable)
                        history.Record(row);
                }
                if (!history.Commit())
                    throw new InvalidOperationException("Process CPU history benchmark commit failed.");
                checksum = unchecked(checksum * 31 + rows.Count);
            }
            sw.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, allocated, processes);
        }

        private static void PrimeHistory(ProcessSamplingHistory history, bool native)
        {
            for (int i = 0; i < 3; i++)
            {
                var rows = history.BeginSnapshot() ??
                    throw new InvalidOperationException("Process CPU history warm-up snapshot is unavailable.");
                foreach (var row in rows)
                {
                    if (row.CpuReadable)
                        history.Record(row);
                }
                if (!history.Commit())
                    throw new InvalidOperationException("Process CPU history warm-up commit failed.");
            }
            if (history.IsNative != native)
                throw new InvalidOperationException("Process CPU history benchmark selected the wrong implementation.");
        }

        private static IEnumerable<CounterCase> CounterCases(Random random, int scenarios)
        {
            long[][] tickPairs =
            {
                new[] { 0L, 0L }, new[] { 0L, 1L }, new[] { 1L, 0L },
                new[] { 10_000_000L, 20_000_000L },
                new[] { 1_000_000_000_000L, 1_000_000_000_001L },
                new[] { long.MaxValue - 1, long.MaxValue }
            };
            int[] logicalCounts = { -1, 0, 1, 2, 16, int.MaxValue };
            foreach (long[] ticks in tickPairs)
            foreach (double window in Windows)
            foreach (int logical in logicalCounts)
            foreach (bool readable in new[] { false, true })
            foreach (bool previousSeen in new[] { false, true })
                yield return new(readable, previousSeen, ticks[0], ticks[1], window, logical);

            foreach (double window in new[] { 0.25, 4.0, 15.0, 60.0 })
            foreach (int logical in new[] { 1, 2, 16 })
            {
                double boundary = (window * logical * 1.05 + 0.25) * 10_000_000.0;
                long center = (long)boundary;
                foreach (long delta in new[] { center - 1, center, center + 1 })
                    yield return new(true, true, 1_000_000L, 1_000_000L + delta, window, logical);
            }

            for (int i = 0; i < scenarios; i++)
            {
                long previous = random.NextInt64(0, long.MaxValue / 2);
                long delta = random.NextInt64(0, 8_000_000_000L);
                yield return new(random.Next(2) == 1, random.Next(2) == 1,
                    previous, Math.Min(long.MaxValue, previous + delta),
                    Windows[random.Next(Windows.Length)], logicalCounts[random.Next(logicalCounts.Length)]);
            }
        }

        private static IEnumerable<CoverageCase> CoverageCases(Random random, int scenarios)
        {
            for (int total = -1; total <= 40; total++)
            for (int comparable = -1; comparable <= 40; comparable++)
            foreach (bool foreground in new[] { false, true })
                yield return new(comparable, total, foreground);
            for (int i = 0; i < scenarios; i++)
                yield return new(random.Next(-2, 300), random.Next(-2, 300), random.Next(2) == 1);
        }

        private static IEnumerable<PercentCase> PercentCases(Random random, int scenarios)
        {
            int[] instances = { -1, 0, 1, 2, 3 };
            int[] logicalCounts = { -1, 0, 1, 2, 16, int.MaxValue };
            foreach (int count in instances)
            foreach (bool comparable in new[] { false, true })
            foreach (double consumed in Consumed)
            foreach (double window in Windows)
            foreach (int logical in logicalCounts)
                yield return new(count, comparable, consumed, window, logical);
            for (int i = 0; i < scenarios; i++)
                yield return new(instances[random.Next(instances.Length)], random.Next(2) == 1,
                    Consumed[random.Next(Consumed.Length)], Windows[random.Next(Windows.Length)],
                    logicalCounts[random.Next(logicalCounts.Length)]);
        }

        private static Verdict Run(CounterCase counter, CoverageCase coverage,
            PercentCase percent, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            return new(
                AiProcessCpuEvidencePolicy.HasComparableCounter(
                    counter.Readable, counter.PreviousSeen,
                    TimeSpan.FromTicks(counter.PreviousTicks), TimeSpan.FromTicks(counter.CurrentTicks),
                    counter.WindowSeconds, counter.LogicalProcessors),
                AiProcessCpuEvidencePolicy.HasRepresentativeCoverage(
                    coverage.ComparableCount, coverage.ProcessCount),
                AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                    coverage.ComparableCount, coverage.ProcessCount, coverage.ForegroundComparable),
                AiProcessCpuEvidencePolicy.Percent(
                    percent.Instances, percent.CounterComparable, percent.ConsumedCpuSeconds,
                    percent.WindowSeconds, percent.LogicalProcessors));
        }

        private static long RunScan(ScanInput input, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            long checksum = 0;
            foreach (CounterCase counter in input.Counters)
            {
                checksum = unchecked(checksum * 31 + (AiProcessCpuEvidencePolicy.HasComparableCounter(
                    counter.Readable, counter.PreviousSeen,
                    TimeSpan.FromTicks(counter.PreviousTicks), TimeSpan.FromTicks(counter.CurrentTicks),
                    counter.WindowSeconds, counter.LogicalProcessors) ? 1 : 0));
            }
            foreach (PercentCase percent in input.PercentCases)
            {
                double? value = AiProcessCpuEvidencePolicy.Percent(
                    percent.Instances, percent.CounterComparable, percent.ConsumedCpuSeconds,
                    percent.WindowSeconds, percent.LogicalProcessors);
                checksum = unchecked(checksum * 31 + (value.HasValue
                    ? BitConverter.DoubleToInt64Bits(value.GetValueOrDefault())
                    : long.MinValue));
            }
            checksum = unchecked(checksum * 31 + (AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                input.Coverage.ComparableCount, input.Coverage.ProcessCount,
                input.Coverage.ForegroundComparable) ? 1 : 0));
            return checksum;
        }

        private static (double Ms, long Bytes) Measure(ScanInput input, int rounds, bool native)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            for (int i = 0; i < rounds; i++)
                checksum += RunScan(input, native);
            sw.Stop();
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        private static ScanInput RealisticScanInput()
        {
            SnapshotProcess[] first = ReadSnapshot();
            Stopwatch sw = Stopwatch.StartNew();
            SnapshotProcess[] second = ReadSnapshot();
            sw.Stop();
            double windowSeconds = Math.Max(0.25, sw.Elapsed.TotalSeconds);
            int logical = Math.Max(1, Environment.ProcessorCount);
            var previous = first.ToDictionary(x => x.Id);
            var counters = new List<CounterCase>(second.Length);
            int comparable = 0;
            foreach (SnapshotProcess process in second)
            {
                bool previousSeen = previous.TryGetValue(process.Id, out SnapshotProcess? old);
                long currentTicks = process.CpuTicks <= long.MaxValue ? (long)process.CpuTicks : 0;
                long previousTicks = previousSeen && old!.CpuTicks <= long.MaxValue ? (long)old.CpuTicks : 0;
                bool readable = process.CpuReadable && process.CpuTicks <= long.MaxValue;
                var counter = new CounterCase(readable, previousSeen, previousTicks,
                    currentTicks, windowSeconds, logical);
                counters.Add(counter);
                if (AiProcessCpuEvidencePolicy.HasComparableCounter(
                        readable, previousSeen, TimeSpan.FromTicks(previousTicks),
                        TimeSpan.FromTicks(currentTicks), windowSeconds, logical))
                    comparable++;
            }

            var percentCases = new List<PercentCase>(TrackedNames.Length);
            foreach (string name in TrackedNames)
            {
                int instances = 0;
                double consumed = 0.0;
                bool processComparable = false;
                foreach (SnapshotProcess process in second)
                {
                    if (!string.Equals(process.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    instances++;
                    if (!previous.TryGetValue(process.Id, out SnapshotProcess? old) ||
                        !process.CpuReadable || process.CpuTicks > long.MaxValue ||
                        old.CpuTicks > long.MaxValue)
                        continue;
                    long previousTicks = (long)old.CpuTicks;
                    long currentTicks = (long)process.CpuTicks;
                    if (currentTicks < previousTicks ||
                        !AiProcessCpuEvidencePolicy.HasComparableCounter(
                            true, true, TimeSpan.FromTicks(previousTicks),
                            TimeSpan.FromTicks(currentTicks), windowSeconds, logical))
                        continue;
                    processComparable = true;
                    consumed += (currentTicks - previousTicks) / 10_000_000.0;
                }
                percentCases.Add(new(instances, processComparable, consumed, windowSeconds, logical));
            }
            return new(counters.ToArray(), percentCases.ToArray(),
                new(comparable, second.Length, comparable > 0), second.Length, comparable, windowSeconds);
        }

        private static SnapshotProcess[] ReadSnapshot()
        {
            const int mode = 6;
            nint needed = RustNativeCore.spanky_get_process_snapshot_utf8(IntPtr.Zero, 0, mode);
            if (needed >= 0 || needed == nint.MinValue || -needed > 32 * 1024 * 1024)
                throw new InvalidOperationException($"Native process snapshot size query failed: {needed}.");
            byte[] buffer = new byte[checked((int)-needed)];
            GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            nint written;
            try
            {
                written = RustNativeCore.spanky_get_process_snapshot_utf8(
                    pinned.AddrOfPinnedObject(), (nuint)buffer.Length, mode);
            }
            finally
            {
                pinned.Free();
            }
            if (written <= 0 || written > buffer.Length)
                throw new InvalidOperationException($"Native process snapshot fill failed: {written}.");
            string text = Encoding.UTF8.GetString(buffer, 0, checked((int)written));
            var result = new List<SnapshotProcess>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length != 6 || !int.TryParse(fields[1], out int id) || id <= 0 ||
                    !ulong.TryParse(fields[3], out ulong ticks) ||
                    !uint.TryParse(fields[5], out uint status) || (status & ~3u) != 0)
                    throw new InvalidOperationException("Native process snapshot row is invalid.");
                result.Add(new(id, fields[0], ticks, (status & 2) != 0));
            }
            return result.ToArray();
        }

        private static bool Same(double? left, double? right) =>
            left.HasValue == right.HasValue &&
            (!left.HasValue || BitConverter.DoubleToInt64Bits(left.GetValueOrDefault()) ==
                BitConverter.DoubleToInt64Bits(right.GetValueOrDefault()));

        private static string Format(double? value) =>
            value.HasValue ? value.Value.ToString("R") : "null";
    }
}
'@

$dllLiteral = [regex]::Match($source, 'private const string DllName = @"([^"]*)";')
if (-not $dllLiteral.Success -or $dllLiteral.Groups[1].Value -ne $NativePath) {
    throw "Native DLL literal does not match the requested path."
}
Add-Type -Language CSharp -TypeDefinition $source
$abi = [SpankyhoOptimizer.Services.AiProcessCpuEvidenceProbe]::Abi()
$result = [SpankyhoOptimizer.Services.AiProcessCpuEvidenceProbe]::Verify($Scenarios, $Rounds, $HistoryRounds, $AdaptiveHistoryRounds)
if ($result -match 'diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"AI_PROCESS_CPU_EVIDENCE_NATIVE_OK $result"
