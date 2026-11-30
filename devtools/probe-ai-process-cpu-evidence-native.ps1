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
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int spanky_ai_known_game(
            [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength);

        internal static bool IsKnownGameProcess(string? name)
        {
            if (name is null || name.Length > 32_768 || !IsAvailable || Version < 0x000D1900)
                return false;
            try { return spanky_ai_known_game(name, (uint)name.Length) == 1; }
            catch (EntryPointNotFoundException) { _available = false; return false; }
            catch (DllNotFoundException) { _available = false; return false; }
            catch (BadImageFormatException) { _available = false; return false; }
        }

        internal static bool IsKnownGameProcessNativeForProbe(string? name)
        {
            if (name is null || name.Length > 32_768) return false;
            try { return spanky_ai_known_game(name, (uint)name.Length) == 1; }
            catch (EntryPointNotFoundException) { _available = false; return false; }
            catch (DllNotFoundException) { _available = false; return false; }
            catch (BadImageFormatException) { _available = false; return false; }
        }

        internal static void SetProcessLoadManagedForProbe(bool managed) =>
            _adaptiveProcessLoadAbi = managed ? 0 : 1;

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

        internal static nint ReadAdaptiveProcessCpuSnapshotRaw(
            ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, bool comparable,
            bool refresh, int foregroundPid, out ulong preparationId) =>
            spanky_get_adaptive_process_cpu_snapshot_utf8(
                handle, buffer, capacity, (byte)(comparable ? 1 : 0),
                (byte)(refresh ? 1 : 0), foregroundPid, out preparationId);

        internal static nint ReadAdaptiveProcessLoadSummaryRaw(
            ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, bool comparable,
            bool refresh, int foregroundPid, double elapsedSeconds, int logicalProcessors,
            out ulong preparationId) =>
            spanky_get_adaptive_process_load_summary_binary(
                handle, buffer, capacity, (byte)(comparable ? 1 : 0),
                (byte)(refresh ? 1 : 0), foregroundPid, elapsedSeconds, logicalProcessors,
                out preparationId);

        internal static bool ReadAdaptiveProcessLoadSummaryLegacy(
            ProcessCpuHistoryHandle handle, bool comparable, bool refresh, int foregroundPid,
            double elapsedSeconds, int logicalProcessors,
            out RustNativeCore.AdaptiveProcessLoadSummary summary, out ulong preparationId,
            out int snapshotLength)
        {
            summary = default!;
            preparationId = 0;
            snapshotLength = 0;
            const int maxSnapshotBytes = 16 * 1024 * 1024;
            const int maxSummaryBytes = 1024 * 1024;
            nint snapshot = IntPtr.Zero;
            nint output = IntPtr.Zero;
            try
            {
                int snapshotCapacity = 128 * 1024;
                ulong nativePreparationId = 0;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    snapshot = Marshal.AllocHGlobal(snapshotCapacity);
                    nint written = ReadAdaptiveProcessCpuSnapshotRaw(
                        handle, snapshot, (nuint)snapshotCapacity, comparable, refresh,
                        foregroundPid, out nativePreparationId);
                    if (written < -1)
                    {
                        long needed = -written;
                        if (needed > maxSnapshotBytes) return false;
                        Marshal.FreeHGlobal(snapshot);
                        snapshot = IntPtr.Zero;
                        snapshotCapacity = (int)needed;
                        continue;
                    }
                    if (written <= 0 || written > snapshotCapacity || nativePreparationId == 0)
                        return false;
                    snapshotLength = (int)written;
                    break;
                }
                if (snapshot == IntPtr.Zero || snapshotLength <= 0) return false;

                int summaryCapacity = 16 * 1024;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    output = Marshal.AllocHGlobal(summaryCapacity);
                    nint written = ReduceAdaptiveProcessLoadRaw(
                        snapshot, (nuint)snapshotLength, elapsedSeconds, logicalProcessors,
                        foregroundPid, output, (nuint)summaryCapacity);
                    if (written < -1)
                    {
                        long needed = -written;
                        if (needed > maxSummaryBytes) return false;
                        Marshal.FreeHGlobal(output);
                        output = IntPtr.Zero;
                        summaryCapacity = (int)needed;
                        continue;
                    }
                    if (written <= 0 || written > summaryCapacity) return false;
                    byte[] bytes = new byte[(int)written];
                    Marshal.Copy(output, bytes, 0, bytes.Length);
                    if (!TryParseAdaptiveProcessLoadSummary(bytes, out var parsed)) return false;
                    summary = parsed;
                    preparationId = nativePreparationId;
                    return true;
                }
                return false;
            }
            finally
            {
                if (snapshot != IntPtr.Zero) Marshal.FreeHGlobal(snapshot);
                if (output != IntPtr.Zero) Marshal.FreeHGlobal(output);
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

    internal readonly record struct LoadInput(
        RustNativeCore.AdaptiveProcessCpuSnapshotRow[] Rows,
        double ElapsedSeconds, int LogicalProcessors, int ForegroundPid);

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
            if (abi < 0x000D6600)
                throw new InvalidOperationException($"Native ABI 0x{abi:X8} is below 0x000D6600.");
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
            if (!RustNativeCore.TryReadAdaptiveProcessLoadSummary(
                    adaptiveHistory, false, false, 0, 1.0, 1,
                    out var loadSummary, out ulong preparationId) ||
                preparationId == 0 ||
                loadSummary.RetainedMask.Length != (loadSummary.ProcessCount + 7) / 8)
                throw new InvalidOperationException("Native adaptive process load reducer is not wired.");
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
            (long loadCompared, int loadProcesses) = VerifyProcessLoad(random, scenarios);
            var loadPerf = MeasureProcessLoadPair(rounds);
            var loadSummaryPerf = MeasureLiveProcessLoadPair(adaptiveHistoryRounds);
            return $"scenarios={scenarios} countersCompared={countersCompared} coverageCompared={coverageCompared} percentsCompared={percentsCompared} diffs={diffs} processes={input.ProcessCount} comparable={input.ComparableCount} percentCalls={input.PercentCases.Length} rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={checksum} historyCompared={historyCompared} historyProcesses={historyProcesses} historyRounds={historyRounds} historyManagedMs={historyPerf.ManagedMs:F3} historyNativeMs={historyPerf.NativeMs:F3} historyManagedBytes={historyPerf.ManagedBytes} historyNativeBytes={historyPerf.NativeBytes} historyBenchmarkProcesses={historyPerf.Processes} adaptiveCompared={adaptiveCompared} adaptiveProcesses={adaptiveProcesses} adaptiveHistoryRounds={adaptiveHistoryRounds} adaptiveManagedMs={adaptivePerf.ManagedMs:F3} adaptiveNativeMs={adaptivePerf.NativeMs:F3} adaptiveManagedBytes={adaptivePerf.ManagedBytes} adaptiveNativeBytes={adaptivePerf.NativeBytes} adaptiveBenchmarkProcesses={adaptivePerf.Processes} loadCompared={loadCompared} loadProcesses={loadProcesses} loadRounds={rounds} loadManagedMs={loadPerf.ManagedMs:F3} loadNativeMs={loadPerf.NativeMs:F3} loadManagedBytes={loadPerf.ManagedBytes} loadNativeBytes={loadPerf.NativeBytes} loadBenchmarkProcesses={loadPerf.Processes} loadSummaryRounds={loadSummaryPerf.Rounds} loadSummaryLegacyMs={loadSummaryPerf.LegacyMs:F3} loadSummaryDirectMs={loadSummaryPerf.DirectMs:F3} loadSummaryLegacyBytes={loadSummaryPerf.LegacyBytes} loadSummaryDirectBytes={loadSummaryPerf.DirectBytes} loadSummaryLegacySnapshotBytes={loadSummaryPerf.LegacySnapshotBytes} loadSummaryLegacyProcesses={loadSummaryPerf.LegacyProcesses} loadSummaryDirectProcesses={loadSummaryPerf.DirectProcesses}";
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(
            int informationClass, IntPtr buffer, int length, out int returnLength);

        private static Dictionary<int, long> ReadProcessCreationTimes()
        {
            const int maxBytes = 64 * 1024 * 1024;
            int capacity = 256 * 1024;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                IntPtr buffer = Marshal.AllocHGlobal(capacity);
                try
                {
                    int status = NtQuerySystemInformation(5, buffer, capacity, out int needed);
                    if (status == unchecked((int)0xC0000004))
                    {
                        if (needed <= 0)
                            needed = capacity * 2;
                        if (needed > maxBytes)
                            throw new InvalidOperationException("Process identity snapshot is too large.");
                        capacity = Math.Max(needed, capacity * 2);
                        continue;
                    }
                    if (status < 0 || needed <= 0 || needed > capacity)
                        throw new InvalidOperationException($"Process identity snapshot failed: 0x{status:X8}.");
                    var result = new Dictionary<int, long>();
                    int pidOffset = IntPtr.Size == 8 ? 80 : 76;
                    int offset = 0;
                    while (offset + pidOffset + IntPtr.Size <= needed)
                    {
                        int next = Marshal.ReadInt32(buffer, offset);
                        long pid = Marshal.ReadIntPtr(buffer, offset + pidOffset).ToInt64();
                        if (pid > 0 && pid <= int.MaxValue)
                            result[(int)pid] = Marshal.ReadInt64(buffer, offset + 32);
                        if (next == 0)
                            return result;
                        if (next < pidOffset + IntPtr.Size || next % 8 != 0 || next > needed - offset)
                            throw new InvalidOperationException("Process identity snapshot row is invalid.");
                        offset += next;
                    }
                    throw new InvalidOperationException("Process identity snapshot ended prematurely.");
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            throw new InvalidOperationException("Process identity snapshot did not stabilize.");
        }

        private static long StableCreationTime(
            Dictionary<int, long> before, Dictionary<int, long> after, int pid) =>
            before.TryGetValue(pid, out long creation) &&
            after.TryGetValue(pid, out long current) && creation == current && creation > 0
                ? creation
                : 0;

        private static (long Compared, int Processes) VerifyHistory()
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            using var history = new ProcessSamplingHistory();
            var oracle = new Dictionary<int, (string Name, long Ticks, long CreationTime)>();
            long compared = 0;
            int processes = 0;
            for (int pass = 0; pass < 8; pass++)
            {
                var creationBefore = ReadProcessCreationTimes();
                var rows = history.BeginSnapshot() ??
                    throw new InvalidOperationException("Native process CPU history snapshot is unavailable.");
                var creationAfter = ReadProcessCreationTimes();
                if (rows.Count == 0)
                    throw new InvalidOperationException("Native process CPU history snapshot is empty.");
                processes = Math.Max(processes, rows.Count);
                bool abandonPrepare = pass == 3;
                var updates = new Dictionary<int, (string Name, long Ticks, long CreationTime)>();
                foreach (var row in rows)
                {
                    long expected = -1;
                    long creationTime = StableCreationTime(creationBefore, creationAfter, row.Id);
                    if (row.CpuReadable && oracle.TryGetValue(row.Id, out var previous) &&
                        string.Equals(previous.Name, row.Name, StringComparison.OrdinalIgnoreCase) &&
                        (creationTime == 0 || previous.CreationTime == 0 ||
                         creationTime == previous.CreationTime))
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
                        updates[row.Id] = (row.Name, ticks, creationTime);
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
            var oracle = new Dictionary<int, (string Name, long Ticks, long CreationTime)>();
            long compared = 0;
            int processes = 0;
            for (int pass = 0; pass < 9; pass++)
            {
                bool comparable = pass != 0;
                bool refresh = pass == 2 || pass == 7;
                int foregroundPid = pass == 3 ? Environment.ProcessId : 0;
                var creationBefore = ReadProcessCreationTimes();
                var rows = history.BeginSnapshot(comparable, refresh, foregroundPid) ??
                    throw new InvalidOperationException("Native adaptive process CPU snapshot is unavailable.");
                var creationAfter = ReadProcessCreationTimes();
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
                var updates = new Dictionary<int, (string Name, long Ticks, long CreationTime)>();
                foreach (var row in rows)
                {
                    (string Name, long Ticks, long CreationTime) previous = default;
                    bool cpuKnown = row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue;
                    long creationTime = StableCreationTime(creationBefore, creationAfter, row.Id);
                    bool previouslySeen = comparable && cpuKnown &&
                        oracle.TryGetValue(row.Id, out previous) &&
                        string.Equals(previous.Name, row.Name, StringComparison.OrdinalIgnoreCase) &&
                        (creationTime == 0 || previous.CreationTime == 0 ||
                         creationTime == previous.CreationTime);
                    long expectedPrevious = previouslySeen ? previous.Ticks : -1;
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
                        updates[row.Id] = (row.Name, checked((long)row.CpuTicks), creationTime);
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

        private static readonly string[] LoadTargetNames =
        {
            "OneDrive", "Dropbox", "EpicGamesLauncher", "qbittorrent",
            "SearchIndexer", "SearchProtocolHost", "SearchFilterHost"
        };

        private sealed class MutableLoadTarget
        {
            internal int Instances;
            internal int Pid;
            internal bool Comparable;
            internal double CpuSeconds;
            internal long WorkingSet;
            internal bool WorkingSetReadable;
        }

        private static (long Compared, int Processes) VerifyProcessLoad(Random random, int scenarios)
        {
            long compared = 0;
            int processes = 0;
            int diffs = 0;
            foreach (LoadInput input in SyntheticLoadInputs())
            {
                VerifyLoadInput(input, compared++, ref processes, ref diffs);
            }
            for (int scenario = 0; scenario < scenarios; scenario++)
            {
                VerifyLoadInput(RandomLoadInput(random), compared++, ref processes, ref diffs);
            }
            (long liveCompared, int liveProcesses) = VerifyLiveProcessLoad();
            if (diffs != 0)
                throw new InvalidOperationException($"PROCESS_LOAD_REDUCER_DIFFS {diffs}");
            return (compared + liveCompared, Math.Max(processes, liveProcesses));
        }

        private static void VerifyLoadInput(LoadInput input, long scenario,
            ref int processes, ref int diffs)
        {
            byte[] raw = SerializeLoadInput(input);
            var expected = ManagedLoadReduce(input, true);
            if (!ReduceNativeRaw(raw, input.ElapsedSeconds, input.LogicalProcessors,
                    input.ForegroundPid, out var actual))
                throw new InvalidOperationException($"PROCESS_LOAD_NATIVE_REJECTED scenario={scenario}");
            processes = Math.Max(processes, input.Rows.Length);
            if (!SameLoadSummary(expected, actual) && diffs++ < 8)
                Console.WriteLine($"PROCESS_LOAD_DIFF scenario={scenario} rows={input.Rows.Length} elapsed={input.ElapsedSeconds:R} logical={input.LogicalProcessors} foreground={input.ForegroundPid} managed={DescribeLoad(expected)} native={DescribeLoad(actual)}");
        }

        private static (long Compared, int Processes) VerifyLiveProcessLoad()
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            RustNativeCore.SetProcessLoadManagedForProbe(false);
            using var history = new AdaptiveProcessCpuHistory();
            using var summaryHistory = new AdaptiveProcessCpuHistory();
            long compared = 0;
            int processes = 0;
            for (int pass = 0; pass < 9; pass++)
            {
                bool comparable = pass != 0;
                bool refresh = pass == 2 || pass == 7;
                int foregroundPid = pass == 3 ? Environment.ProcessId : 0;
                var rows = history.BeginSnapshot(comparable, refresh, foregroundPid) ??
                    throw new InvalidOperationException("Live process load snapshot is unavailable.");
                if (rows.Count == 0)
                    throw new InvalidOperationException("Live process load snapshot is empty.");
                var input = new LoadInput(rows.ToArray(), 1.0,
                    Math.Max(1, Environment.ProcessorCount), foregroundPid);
                int liveDiffs = 0;
                VerifyLoadInput(input, compared++, ref processes, ref liveDiffs);
                if (liveDiffs != 0)
                    throw new InvalidOperationException($"PROCESS_LOAD_LIVE_DIFFS {liveDiffs}");
                foreach (var row in rows)
                {
                    if (row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue)
                        history.Record(row);
                }
                if (!history.Commit())
                    throw new InvalidOperationException("Live process load history commit failed.");

                if (!summaryHistory.TryBeginLoadSummary(comparable, refresh, foregroundPid,
                        input.ElapsedSeconds, input.LogicalProcessors, out var summary) ||
                    !summaryHistory.IsNative ||
                    summary.RetainedMask.Length != (summary.ProcessCount + 7) / 8 ||
                    !summaryHistory.Commit())
                    throw new InvalidOperationException("Native process load summary prepare/commit failed.");
            }

            using (var handle = RustNativeCore.CreateAdaptiveProcessCpuHistory() ??
                throw new InvalidOperationException("Process load stale-generation guard handle is unavailable."))
            {
                if (!RustNativeCore.TryReadAdaptiveProcessLoadSummary(
                        handle, false, false, 0, 1.0, 1, out var first, out ulong firstId) ||
                    !RustNativeCore.TryReadAdaptiveProcessCpuSnapshot(
                        handle, false, false, 0, out var rows, out ulong secondId) || rows is null)
                    throw new InvalidOperationException("Process load stale-generation prepare failed.");
                byte[] mask = new byte[(rows.Count + 7) / 8];
                for (int index = 0; index < rows.Count; index++)
                {
                    var row = rows[index];
                    if (row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue)
                        mask[index / 8] |= (byte)(1u << (index % 8));
                }
                if (RustNativeCore.TryCommitProcessCpuHistory(
                        handle, firstId, first.RetainedMask, first.ProcessCount) ||
                    !RustNativeCore.TryCommitProcessCpuHistory(handle, secondId, mask, rows.Count))
                    throw new InvalidOperationException("Process load stale generation was not invalidated.");
            }

            RustNativeCore.SetProcessLoadManagedForProbe(true);
            using (var fallback = new AdaptiveProcessCpuHistory())
            {
                if (fallback.TryBeginLoadSummary(true, false, 0, 1.0, 1, out _) ||
                    !fallback.IsNative)
                    throw new InvalidOperationException("Process load reducer fallback disabled native history.");
                var rows = fallback.BeginSnapshot(true, false, 0) ??
                    throw new InvalidOperationException("Process load reducer fallback snapshot is unavailable.");
                foreach (var row in rows)
                {
                    if (row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue)
                        fallback.Record(row);
                }
                if (!fallback.Commit())
                    throw new InvalidOperationException("Process load reducer fallback commit failed.");
            }
            RustNativeCore.SetProcessLoadManagedForProbe(false);
            VerifyDirectSummaryBoundaries();
            VerifyReducerBoundaries();
            return (compared, processes);
        }

        private static void VerifyDirectSummaryBoundaries()
        {
            using var handle = RustNativeCore.CreateAdaptiveProcessCpuHistory() ??
                throw new InvalidOperationException("Direct process load summary handle is unavailable.");
            if (RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                    handle, IntPtr.Zero, 1, false, false, 0, 1.0, 1, out _) != -1 ||
                RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                    handle, IntPtr.Zero, 0, false, false, 0, 0.0, 1, out _) != -1 ||
                RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                    handle, IntPtr.Zero, 0, false, false, -1, 1.0, 1, out _) != -1)
                throw new InvalidOperationException("Direct process load summary accepted invalid input.");
            nint sized = RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                handle, IntPtr.Zero, 0, false, false, 0, 1.0, 1, out ulong sizedId);
            if (sized >= -1 || sizedId == 0)
                throw new InvalidOperationException("Direct process load summary sizing failed.");

            const int capacity = 1024 * 1024;
            nint tiny = Marshal.AllocHGlobal(1);
            nint output = Marshal.AllocHGlobal(capacity);
            try
            {
                nint tinyWritten = RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                    handle, tiny, 1, false, false, 0, 1.0, 1, out ulong tinyId);
                nint written = RustNativeCore.ReadAdaptiveProcessLoadSummaryRaw(
                    handle, output, (nuint)capacity, false, false, 0, 1.0, 1, out ulong preparationId);
                if (tinyWritten >= -1 || tinyId == 0 || written <= 0 ||
                    written > capacity || preparationId == 0)
                    throw new InvalidOperationException("Direct process load summary buffer contract failed.");
                byte[] bytes = new byte[(int)written];
                Marshal.Copy(output, bytes, 0, bytes.Length);
                if (!RustNativeCore.TryParseAdaptiveProcessLoadSummary(bytes, out var summary) ||
                    !RustNativeCore.TryCommitProcessCpuHistory(
                        handle, preparationId, summary.RetainedMask, summary.ProcessCount))
                    throw new InvalidOperationException("Direct process load summary parse/commit failed.");
            }
            finally
            {
                Marshal.FreeHGlobal(tiny);
                Marshal.FreeHGlobal(output);
            }

            using var rejected = new AdaptiveProcessCpuHistory();
            if (rejected.TryBeginLoadSummary(false, false, -1, 1.0, 1, out _))
                throw new InvalidOperationException("Direct process load summary accepted a negative foreground PID.");
        }

        private static void VerifyReducerBoundaries()
        {
            byte[] valid = SerializeLoadInput(SyntheticLoadInputs().First());
            if (RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    IntPtr.Zero, 0, 1.0, 1, 0, IntPtr.Zero, 0) != -1 ||
                RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    IntPtr.Zero, 0, 1.0, 1, 0, IntPtr.Zero, 1) != -1 ||
                ReduceNativeRaw(Array.Empty<byte>(), 1.0, 1, 0, out _) ||
                ReduceNativeRaw(new byte[] { 0xFF }, 1.0, 1, 0, out _) ||
                ReduceNativeRaw(Encoding.UTF8.GetBytes(" \t1\t0\t0\t0\t3\t-1\n"),
                    1.0, 1, 0, out _) ||
                ReduceNativeRaw(Encoding.UTF8.GetBytes("Good\t1\t0\t0\t0\t8\t-1\n"),
                    1.0, 1, 0, out _) ||
                ReduceNativeRaw(Encoding.UTF8.GetBytes("Good\t1\t0\t0\t0\t4\t-1\n"),
                    1.0, 1, 0, out _) ||
                ReduceNativeRaw(valid, 0.0, 1, 0, out _) ||
                ReduceNativeRaw(valid, 1.0, 0, 0, out _) ||
                ReduceNativeRaw(valid, 1.0, 1, -1, out _))
                throw new InvalidOperationException("Native process load reducer accepted invalid input.");

            nint snapshot = Marshal.AllocHGlobal(valid.Length);
            nint tiny = Marshal.AllocHGlobal(1);
            try
            {
                Marshal.Copy(valid, 0, snapshot, valid.Length);
                nint needed = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    snapshot, (nuint)valid.Length, 1.0, 1, 0, IntPtr.Zero, 0);
                nint written = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    snapshot, (nuint)valid.Length, 1.0, 1, 0, tiny, 1);
                if (needed >= -1 || written != needed)
                    throw new InvalidOperationException("Native process load reducer sizing contract failed.");
            }
            finally
            {
                Marshal.FreeHGlobal(snapshot);
                Marshal.FreeHGlobal(tiny);
            }
        }

        private static IEnumerable<LoadInput> SyntheticLoadInputs()
        {
            var rows = new[]
            {
                LoadRow("OneDrive", 10, 1024, 20_000_000, 2, 3, 10_000_000),
                LoadRow("cs2.exe", 20, 2048, 30_000_000, 4, 3, 10_000_000),
                LoadRow("onedrive", 30, 4096, 5_000_000, 1, 2, 40_000_000),
                LoadRow("DROPBOX", 40, 8192, 50_000_000, 3, 3, 40_000_000),
                LoadRow("EpicGamesLauncher", 50, 16384, 60_000_000, 5, 3, 50_000_000),
                LoadRow("EpicGamesLauncher", 60, 32768, 70_000_000, 6, 3, 60_000_000),
                LoadRow("qbittorrent", 70, 65536, 80_000_000, 7, 3, 70_000_000),
                LoadRow("SearchIndexer", 80, 131072, 90_000_000, 8, 3, 80_000_000),
                LoadRow("SearchProtocolHost", 90, 262144, 100_000_000, 9, 3, 90_000_000),
                LoadRow("SearchFilterHost", 100, 524288, 110_000_000, 10, 3, 100_000_000),
                LoadRow("Unknown", 110, 0, ulong.MaxValue, 11, 2, -1),
                LoadRow("Unreadable", 120, 0, 0, 12, 1, 10_000_000),
                LoadRow("Reused", 130, 0, 21_000_000, 13, 7, 20_000_000),
                LoadRow("FirstForeground", 20, 0, 40_000_000, 14, 2, -1),
                LoadRow("LastForeground", 20, 0, 41_000_000, 15, 2, -1)
            };
            foreach (double elapsed in new[] { 0.25, 4.0, 60.0, 1e-300, double.MaxValue })
            foreach (int logical in new[] { 1, 16, int.MaxValue })
            foreach (int foreground in new[] { 0, 20, 999 })
                yield return NewLoadInput(elapsed, logical, foreground, rows);

            yield return NewLoadInput(1.0, 1, 0,
                LoadRow("A", 1, 0, 0, int.MaxValue, 3, -1),
                LoadRow("B", 2, 0, 0, int.MaxValue, 3, -1),
                LoadRow("C", 3, 0, 0, 1, 3, -1));
            yield return NewLoadInput(1.0, 1, 0,
                LoadRow("TieFirst", 1, 0, 10_000_000, 1, 3, 0),
                LoadRow("TieSecond", 2, 0, 20_000_000, 1, 3, 10_000_000));
        }

        private static LoadInput RandomLoadInput(Random random)
        {
            string[] names =
            {
                "OneDrive", "onedrive", "Dropbox", "DROPBOX", "EpicGamesLauncher",
                "qbittorrent", "SearchIndexer", "SearchProtocolHost", "SearchFilterHost",
                "cs2.exe", "CS2.EXE", "Unknown", "Proces-český"
            };
            ulong[] ticks =
            {
                0, 1, 10_000_000, (ulong)long.MaxValue, (ulong)long.MaxValue + 1, ulong.MaxValue
            };
            int count = random.Next(1, 49);
            var rows = new RustNativeCore.AdaptiveProcessCpuSnapshotRow[count];
            for (int index = 0; index < count; index++)
            {
                ulong current = random.Next(4) == 0
                    ? ticks[random.Next(ticks.Length)]
                    : (ulong)random.NextInt64(0, 8_000_000_000L);
                long previous = random.Next(4) == 0 ? -1 : random.NextInt64(0, 8_000_000_000L);
                uint status = (uint)random.Next(8);
                if ((status & 4u) != 0 && previous < 0) previous = 0;
                rows[index] = LoadRow(names[random.Next(names.Length)], random.Next(1, 1001),
                    random.NextInt64(0, 1L << 40), current,
                    random.Next(20) == 0 ? int.MaxValue : random.Next(0, 65), status, previous);
            }
            int foreground = random.Next(3) == 0 ? 0 : rows[random.Next(rows.Length)].Id;
            double[] windows = { 0.25, 4.0, 15.0, 60.0, 1e-300, double.MaxValue };
            int[] logicalCounts = { 1, 2, 16, int.MaxValue };
            return NewLoadInput(windows[random.Next(windows.Length)],
                logicalCounts[random.Next(logicalCounts.Length)], foreground, rows);
        }

        private static RustNativeCore.AdaptiveProcessCpuSnapshotRow LoadRow(
            string name, int id, long workingSet, ulong ticks, int threads,
            uint status, long previous) =>
            new(0, name, id, workingSet, ticks, threads, (status & 1u) != 0,
                (status & 2u) != 0, previous, (status & 4u) != 0);

        private static LoadInput NewLoadInput(double elapsed, int logical, int foreground,
            params RustNativeCore.AdaptiveProcessCpuSnapshotRow[] rows)
        {
            var indexed = new RustNativeCore.AdaptiveProcessCpuSnapshotRow[rows.Length];
            for (int index = 0; index < rows.Length; index++)
                indexed[index] = rows[index] with { Index = index };
            return new(indexed, elapsed, logical, foreground);
        }

        private static byte[] SerializeLoadInput(LoadInput input)
        {
            var text = new StringBuilder(input.Rows.Length * 96);
            foreach (var row in input.Rows)
            {
                uint status = (row.WorkingSetReadable ? 1u : 0u) |
                    (row.CpuReadable ? 2u : 0u) | (row.NameReused ? 4u : 0u);
                text.Append(row.Name).Append('\t')
                    .Append(row.Id.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(row.WorkingSetBytes.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(row.CpuTicks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(row.ThreadCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(status.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(row.PreviousCpuTicks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return Encoding.UTF8.GetBytes(text.ToString());
        }

        private static RustNativeCore.AdaptiveProcessLoadSummary ManagedLoadReduce(
            LoadInput input, bool forceManagedPolicy)
        {
            RustNativeCore.ForceManaged = forceManagedPolicy;
            var targets = new MutableLoadTarget[LoadTargetNames.Length];
            for (int index = 0; index < targets.Length; index++)
                targets[index] = new MutableLoadTarget();
            int comparableCount = 0, invalidDeltas = 0, reusedNames = 0, nativeNames = 0;
            int threadCount = 0;
            bool foregroundFound = false, foregroundComparable = false, gameActive = false;
            string foregroundProcess = string.Empty, topProcess = string.Empty;
            double totalCpuSeconds = 0, topCpuSeconds = 0;
            byte[] retained = new byte[(input.Rows.Length + 7) / 8];
            for (int index = 0; index < input.Rows.Length; index++)
            {
                var row = input.Rows[index];
                threadCount = (int)Math.Min(int.MaxValue, (long)threadCount + row.ThreadCount);
                bool previouslySeen = row.PreviousCpuTicks >= 0;
                bool cpuKnown = row.CpuReadable && row.CpuTicks <= (ulong)long.MaxValue;
                TimeSpan previousCpu = previouslySeen ? TimeSpan.FromTicks(row.PreviousCpuTicks) : default;
                TimeSpan cpu = cpuKnown ? TimeSpan.FromTicks((long)row.CpuTicks) : default;
                bool comparable = AiProcessCpuEvidencePolicy.HasComparableCounter(
                    cpuKnown, previouslySeen, previousCpu, cpu,
                    input.ElapsedSeconds, input.LogicalProcessors);
                if (comparable) comparableCount++;
                else if (cpuKnown && previouslySeen) invalidDeltas++;
                if (row.NameReused) reusedNames++;
                else nativeNames++;
                if (cpuKnown) retained[index / 8] |= (byte)(1u << (index % 8));
                if (input.ForegroundPid != 0 && row.Id == input.ForegroundPid)
                {
                    foregroundFound = true;
                    foregroundComparable = comparable;
                    foregroundProcess = row.Name;
                }
                if (RustNativeCore.IsKnownGameProcessNativeForProbe(row.Name))
                    gameActive = true;
                int targetIndex = Array.FindIndex(LoadTargetNames,
                    name => string.Equals(name, row.Name, StringComparison.OrdinalIgnoreCase));
                if (targetIndex >= 0)
                {
                    var target = targets[targetIndex];
                    target.Instances++;
                    target.Pid = row.Id;
                    target.Comparable = comparable;
                    if (target.Instances == 1)
                    {
                        target.WorkingSet = row.WorkingSetBytes;
                        target.WorkingSetReadable = row.WorkingSetReadable;
                    }
                    else
                    {
                        target.WorkingSet = 0;
                        target.WorkingSetReadable = false;
                    }
                }
                if (comparable)
                {
                    double delta = (cpu - previousCpu).TotalSeconds;
                    if (delta > 0)
                    {
                        totalCpuSeconds += delta;
                        if (targetIndex >= 0) targets[targetIndex].CpuSeconds += delta;
                        if (delta > topCpuSeconds)
                        {
                            topCpuSeconds = delta;
                            topProcess = row.Name;
                        }
                    }
                }
            }
            int duplicates = 0;
            var result = new RustNativeCore.AdaptiveProcessLoadTarget[targets.Length];
            for (int index = 0; index < targets.Length; index++)
            {
                var target = targets[index];
                if (target.Instances > 1) duplicates += target.Instances;
                result[index] = new(target.Instances, target.Instances == 1 ? target.Pid : 0,
                    target.Comparable,
                    target.Instances == 1 && target.Comparable
                        ? AiProcessCpuEvidencePolicy.Percent(1, true, target.CpuSeconds,
                            input.ElapsedSeconds, input.LogicalProcessors)
                        : null,
                    target.WorkingSet, target.WorkingSetReadable);
            }
            bool representative = AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                comparableCount, input.Rows.Length, foregroundComparable);
            RustNativeCore.ForceManaged = false;
            return new(input.Rows.Length, threadCount, comparableCount, invalidDeltas,
                reusedNames, nativeNames, foregroundFound, foregroundComparable,
                foregroundProcess, gameActive,
                Math.Clamp(totalCpuSeconds / input.ElapsedSeconds * 100d / input.LogicalProcessors,
                    0d, 100d), topProcess,
                Math.Clamp(topCpuSeconds / input.ElapsedSeconds * 100d / input.LogicalProcessors,
                    0d, 100d), duplicates, representative, retained, result);
        }

        private static RustNativeCore.AdaptiveProcessLoadSummary ManagedLoadReduceRaw(
            byte[] raw, double elapsed, int logical, int foreground)
        {
            if (!RustNativeCore.TryParseAdaptiveProcessCpuRows(raw, out var rows))
                throw new InvalidOperationException("Managed process load A/B row parsing failed.");
            return ManagedLoadReduce(new LoadInput(rows.ToArray(), elapsed, logical, foreground), false);
        }

        private static bool ReduceNativeRaw(byte[] raw, double elapsed, int logical,
            int foreground, out RustNativeCore.AdaptiveProcessLoadSummary summary)
        {
            summary = default!;
            if (raw.Length == 0) return false;
            nint snapshot = Marshal.AllocHGlobal(raw.Length);
            nint output = IntPtr.Zero;
            try
            {
                Marshal.Copy(raw, 0, snapshot, raw.Length);
                nint sized = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    snapshot, (nuint)raw.Length, elapsed, logical, foreground, IntPtr.Zero, 0);
                if (sized >= -1) return false;
                int needed = checked((int)-sized);
                output = Marshal.AllocHGlobal(needed);
                nint written = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    snapshot, (nuint)raw.Length, elapsed, logical, foreground,
                    output, (nuint)needed);
                if (written != needed) return false;
                byte[] bytes = new byte[(int)written];
                Marshal.Copy(output, bytes, 0, bytes.Length);
                return RustNativeCore.TryParseAdaptiveProcessLoadSummary(bytes, out summary);
            }
            finally
            {
                Marshal.FreeHGlobal(snapshot);
                Marshal.FreeHGlobal(output);
            }
        }

        private static bool SameLoadSummary(RustNativeCore.AdaptiveProcessLoadSummary left,
            RustNativeCore.AdaptiveProcessLoadSummary right) =>
            left.ProcessCount == right.ProcessCount &&
            left.ProcessThreadCount == right.ProcessThreadCount &&
            left.ComparableCpuCounters == right.ComparableCpuCounters &&
            left.InvalidCpuCounterDeltas == right.InvalidCpuCounterDeltas &&
            left.ReusedProcessNames == right.ReusedProcessNames &&
            left.NativeProcessNames == right.NativeProcessNames &&
            left.ForegroundFound == right.ForegroundFound &&
            left.ForegroundCpuComparable == right.ForegroundCpuComparable &&
            string.Equals(left.ForegroundProcess, right.ForegroundProcess, StringComparison.Ordinal) &&
            left.GameActive == right.GameActive &&
            BitConverter.DoubleToInt64Bits(left.TotalPercent) == BitConverter.DoubleToInt64Bits(right.TotalPercent) &&
            string.Equals(left.TopProcess, right.TopProcess, StringComparison.Ordinal) &&
            BitConverter.DoubleToInt64Bits(left.TopPercent) == BitConverter.DoubleToInt64Bits(right.TopPercent) &&
            left.DuplicateWorkingSetCandidates == right.DuplicateWorkingSetCandidates &&
            left.HasRepresentativeCpuCoverage == right.HasRepresentativeCpuCoverage &&
            left.RetainedMask.AsSpan().SequenceEqual(right.RetainedMask) &&
            left.Targets.Length == right.Targets.Length &&
            left.Targets.Zip(right.Targets).All(pair =>
                pair.First.Instances == pair.Second.Instances &&
                pair.First.ProcessId == pair.Second.ProcessId &&
                pair.First.CpuComparable == pair.Second.CpuComparable &&
                Same(pair.First.CpuPercent, pair.Second.CpuPercent) &&
                pair.First.WorkingSetBytes == pair.Second.WorkingSetBytes &&
                pair.First.WorkingSetReadable == pair.Second.WorkingSetReadable);

        private static string DescribeLoad(RustNativeCore.AdaptiveProcessLoadSummary value) =>
            $"p={value.ProcessCount} t={value.ProcessThreadCount} c={value.ComparableCpuCounters} i={value.InvalidCpuCounterDeltas} r={value.ReusedProcessNames} n={value.NativeProcessNames} fg={value.ForegroundFound}/{value.ForegroundCpuComparable}/{value.ForegroundProcess} game={value.GameActive} total={value.TotalPercent:R} top={value.TopProcess}/{value.TopPercent:R} dup={value.DuplicateWorkingSetCandidates} cov={value.HasRepresentativeCpuCoverage} mask={Convert.ToHexString(value.RetainedMask)} targets={string.Join(';', value.Targets.Select(x => $"{x.Instances}/{x.ProcessId}/{x.CpuComparable}/{Format(x.CpuPercent)}/{x.WorkingSetBytes}/{x.WorkingSetReadable}"))}";

        private static long LoadChecksum(RustNativeCore.AdaptiveProcessLoadSummary value)
        {
            long checksum = 0;
            checksum = unchecked(checksum * 31 + value.ProcessCount);
            checksum = unchecked(checksum * 31 + value.ProcessThreadCount);
            checksum = unchecked(checksum * 31 + value.ComparableCpuCounters);
            checksum = unchecked(checksum * 31 + value.InvalidCpuCounterDeltas);
            checksum = unchecked(checksum * 31 + value.ReusedProcessNames);
            checksum = unchecked(checksum * 31 + value.NativeProcessNames);
            checksum = unchecked(checksum * 31 + (value.ForegroundFound ? 1 : 0));
            checksum = unchecked(checksum * 31 + (value.ForegroundCpuComparable ? 1 : 0));
            checksum = unchecked(checksum * 31 + value.ForegroundProcess.GetHashCode(StringComparison.Ordinal));
            checksum = unchecked(checksum * 31 + (value.GameActive ? 1 : 0));
            checksum = unchecked(checksum * 31 + BitConverter.DoubleToInt64Bits(value.TotalPercent));
            checksum = unchecked(checksum * 31 + value.TopProcess.GetHashCode(StringComparison.Ordinal));
            checksum = unchecked(checksum * 31 + BitConverter.DoubleToInt64Bits(value.TopPercent));
            checksum = unchecked(checksum * 31 + value.DuplicateWorkingSetCandidates);
            checksum = unchecked(checksum * 31 + (value.HasRepresentativeCpuCoverage ? 1 : 0));
            foreach (byte bit in value.RetainedMask) checksum = unchecked(checksum * 31 + bit);
            foreach (var target in value.Targets)
            {
                checksum = unchecked(checksum * 31 + target.Instances);
                checksum = unchecked(checksum * 31 + target.ProcessId);
                checksum = unchecked(checksum * 31 + (target.CpuComparable ? 1 : 0));
                checksum = unchecked(checksum * 31 + (target.CpuPercent.HasValue
                    ? BitConverter.DoubleToInt64Bits(target.CpuPercent.GetValueOrDefault())
                    : long.MinValue));
                checksum = unchecked(checksum * 31 + target.WorkingSetBytes);
                checksum = unchecked(checksum * 31 + (target.WorkingSetReadable ? 1 : 0));
            }
            return checksum;
        }

        private static (int Rounds, double LegacyMs, long LegacyBytes, int LegacyProcesses,
            long LegacySnapshotBytes, double DirectMs, long DirectBytes, int DirectProcesses)
            MeasureLiveProcessLoadPair(int rounds)
        {
            RustNativeCore.ForceManaged = false;
            RustNativeCore.SetProcessHistoryManagedForProbe(false);
            RustNativeCore.SetProcessLoadManagedForProbe(false);
            using var legacyHandle = RustNativeCore.CreateAdaptiveProcessCpuHistory() ??
                throw new InvalidOperationException("Legacy process load summary handle is unavailable.");
            using var directHistory = new AdaptiveProcessCpuHistory();
            int logical = Math.Max(1, Environment.ProcessorCount);
            for (int warmup = 0; warmup < 3; warmup++)
            {
                if (!RustNativeCore.ReadAdaptiveProcessLoadSummaryLegacy(
                        legacyHandle, false, false, 0, 1.0, logical, out var legacySummary,
                        out ulong legacyId, out _) ||
                    !RustNativeCore.TryCommitProcessCpuHistory(
                        legacyHandle, legacyId, legacySummary.RetainedMask, legacySummary.ProcessCount) ||
                    !directHistory.TryBeginLoadSummary(false, false, 0, 1.0, logical, out _) ||
                    !directHistory.Commit())
                    throw new InvalidOperationException("Live process load summary warmup failed.");
            }

            var legacySamples = new List<double>();
            var directSamples = new List<double>();
            long legacyBytes = 0, directBytes = 0, legacySnapshotBytes = 0;
            int legacyProcesses = 0, directProcesses = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                double legacyMs, directMs;
                long legacyAllocated, directAllocated, snapshotBytes;
                int legacyObserved, directObserved;
                if (repeat % 2 == 0)
                {
                    (legacyMs, legacyAllocated, legacyObserved, snapshotBytes) =
                        MeasureLiveProcessLoadLegacyOne(legacyHandle, logical, rounds);
                    (directMs, directAllocated, directObserved) =
                        MeasureLiveProcessLoadDirectOne(directHistory, logical, rounds);
                }
                else
                {
                    (directMs, directAllocated, directObserved) =
                        MeasureLiveProcessLoadDirectOne(directHistory, logical, rounds);
                    (legacyMs, legacyAllocated, legacyObserved, snapshotBytes) =
                        MeasureLiveProcessLoadLegacyOne(legacyHandle, logical, rounds);
                }
                legacySamples.Add(legacyMs);
                directSamples.Add(directMs);
                legacyBytes = legacyAllocated;
                directBytes = directAllocated;
                legacySnapshotBytes = snapshotBytes;
                legacyProcesses = legacyObserved;
                directProcesses = directObserved;
            }
            legacySamples.Sort();
            directSamples.Sort();
            return (rounds, legacySamples[2], legacyBytes, legacyProcesses, legacySnapshotBytes,
                directSamples[2], directBytes, directProcesses);
        }

        private static (double Ms, long Bytes, int Processes, long SnapshotBytes)
            MeasureLiveProcessLoadLegacyOne(RustNativeCore.ProcessCpuHistoryHandle handle, int logical, int rounds)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var stopwatch = Stopwatch.StartNew();
            long checksum = 0, snapshotBytes = 0;
            int processes = 0;
            for (int round = 0; round < rounds; round++)
            {
                bool refresh = round % 7 == 0;
                int foreground = round % 11 == 0 ? Environment.ProcessId : 0;
                if (!RustNativeCore.ReadAdaptiveProcessLoadSummaryLegacy(
                        handle, true, refresh, foreground, 1.0, logical, out var summary,
                        out ulong preparationId, out int snapshotLength) ||
                    !RustNativeCore.TryCommitProcessCpuHistory(
                        handle, preparationId, summary.RetainedMask, summary.ProcessCount))
                    throw new InvalidOperationException("Live legacy process load summary measurement failed.");
                processes = Math.Max(processes, summary.ProcessCount);
                snapshotBytes += snapshotLength;
                checksum += LoadChecksum(summary);
            }
            stopwatch.Stop();
            GC.KeepAlive(checksum);
            return (stopwatch.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, processes, snapshotBytes);
        }

        private static (double Ms, long Bytes, int Processes)
            MeasureLiveProcessLoadDirectOne(AdaptiveProcessCpuHistory history, int logical, int rounds)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var stopwatch = Stopwatch.StartNew();
            long checksum = 0;
            int processes = 0;
            for (int round = 0; round < rounds; round++)
            {
                bool refresh = round % 7 == 0;
                int foreground = round % 11 == 0 ? Environment.ProcessId : 0;
                if (!history.TryBeginLoadSummary(true, refresh, foreground, 1.0, logical,
                        out var summary) || !history.IsNative || !history.Commit())
                    throw new InvalidOperationException("Live direct process load summary measurement failed.");
                processes = Math.Max(processes, summary.ProcessCount);
                checksum += LoadChecksum(summary);
            }
            stopwatch.Stop();
            GC.KeepAlive(checksum);
            return (stopwatch.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, processes);
        }

        private static (double ManagedMs, long ManagedBytes, double NativeMs,
            long NativeBytes, int Processes) MeasureProcessLoadPair(int rounds)
        {
            var rows = new RustNativeCore.AdaptiveProcessCpuSnapshotRow[384];
            for (int index = 0; index < rows.Length; index++)
            {
                uint status = (uint)(index % 8);
                long previous = index % 5 == 0 ? -1 : (long)(index % 17) * 10_000_000L;
                if ((status & 4u) != 0 && previous < 0) previous = 0;
                rows[index] = LoadRow(LoadTargetNames[index % LoadTargetNames.Length],
                    1000 + index, (long)(index % 23) * 1_048_576L,
                    (ulong)(index % 29) * 10_000_000L, index % 19, status, previous);
            }
            var input = NewLoadInput(4.0, 16, 1000, rows);
            byte[] raw = SerializeLoadInput(input);
            using var reducer = new NativeLoadReducer(raw);
            for (int warmup = 0; warmup < 3; warmup++)
            {
                ManagedLoadReduceRaw(raw, input.ElapsedSeconds, input.LogicalProcessors,
                    input.ForegroundPid);
                reducer.Reduce(input.ElapsedSeconds, input.LogicalProcessors, input.ForegroundPid, out _);
            }
            var managedSamples = new List<double>();
            var nativeSamples = new List<double>();
            long managedBytes = 0, nativeBytes = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                double managedMs, nativeMs;
                long managedAllocated, nativeAllocated, managedChecksum, nativeChecksum;
                if (repeat % 2 == 0)
                {
                    (managedMs, managedAllocated, managedChecksum) = MeasureManagedLoadOne(
                        raw, input.ElapsedSeconds, input.LogicalProcessors, input.ForegroundPid, rounds);
                    (nativeMs, nativeAllocated, nativeChecksum) = MeasureNativeLoadOne(
                        reducer, input, rounds);
                }
                else
                {
                    (nativeMs, nativeAllocated, nativeChecksum) = MeasureNativeLoadOne(
                        reducer, input, rounds);
                    (managedMs, managedAllocated, managedChecksum) = MeasureManagedLoadOne(
                        raw, input.ElapsedSeconds, input.LogicalProcessors, input.ForegroundPid, rounds);
                }
                if (managedChecksum != nativeChecksum)
                    throw new InvalidOperationException("Process load A/B checksum differs.");
                managedSamples.Add(managedMs);
                nativeSamples.Add(nativeMs);
                managedBytes = managedAllocated;
                nativeBytes = nativeAllocated;
            }
            RustNativeCore.ForceManaged = false;
            managedSamples.Sort();
            nativeSamples.Sort();
            return (managedSamples[2], managedBytes, nativeSamples[2], nativeBytes, rows.Length);
        }

        private static (double Ms, long Bytes, long Checksum) MeasureManagedLoadOne(
            byte[] raw, double elapsed, int logical, int foreground, int rounds)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            for (int round = 0; round < rounds; round++)
                checksum += LoadChecksum(ManagedLoadReduceRaw(raw, elapsed, logical, foreground));
            sw.Stop();
            RustNativeCore.ForceManaged = false;
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, checksum);
        }

        private static (double Ms, long Bytes, long Checksum) MeasureNativeLoadOne(
            NativeLoadReducer reducer, LoadInput input, int rounds)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            for (int round = 0; round < rounds; round++)
            {
                if (!reducer.Reduce(input.ElapsedSeconds, input.LogicalProcessors,
                        input.ForegroundPid, out var summary))
                    throw new InvalidOperationException("Native process load A/B reduction failed.");
                checksum += LoadChecksum(summary);
            }
            sw.Stop();
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, checksum);
        }

        private sealed class NativeLoadReducer : IDisposable
        {
            private nint _snapshot;
            private nint _output;
            private int _snapshotLength;
            private int _outputCapacity;

            internal NativeLoadReducer(byte[] snapshot)
            {
                _snapshotLength = snapshot.Length;
                _snapshot = Marshal.AllocHGlobal(_snapshotLength);
                Marshal.Copy(snapshot, 0, _snapshot, _snapshotLength);
            }

            internal bool Reduce(double elapsed, int logical, int foreground,
                out RustNativeCore.AdaptiveProcessLoadSummary summary)
            {
                if (_output == IntPtr.Zero)
                {
                    nint sized = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                        _snapshot, (nuint)_snapshotLength, elapsed, logical, foreground,
                        IntPtr.Zero, 0);
                    if (sized >= -1)
                    {
                        summary = default!;
                        return false;
                    }
                    _outputCapacity = checked((int)-sized);
                    _output = Marshal.AllocHGlobal(_outputCapacity);
                }
                nint written = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                    _snapshot, (nuint)_snapshotLength, elapsed, logical, foreground,
                    _output, (nuint)_outputCapacity);
                if (written <= 0)
                {
                    if (written >= -1)
                    {
                        summary = default!;
                        return false;
                    }
                    long needed = -written;
                    if (_output != IntPtr.Zero) Marshal.FreeHGlobal(_output);
                    _outputCapacity = checked((int)needed);
                    _output = Marshal.AllocHGlobal(_outputCapacity);
                    written = RustNativeCore.ReduceAdaptiveProcessLoadRaw(
                        _snapshot, (nuint)_snapshotLength, elapsed, logical, foreground,
                        _output, (nuint)_outputCapacity);
                }
                if (written <= 0 || written > _outputCapacity)
                {
                    summary = default!;
                    return false;
                }
                byte[] bytes = new byte[(int)written];
                Marshal.Copy(_output, bytes, 0, bytes.Length);
                return RustNativeCore.TryParseAdaptiveProcessLoadSummary(bytes, out summary);
            }

            public void Dispose()
            {
                if (_snapshot != IntPtr.Zero) Marshal.FreeHGlobal(_snapshot);
                if (_output != IntPtr.Zero) Marshal.FreeHGlobal(_output);
                _snapshot = _output = IntPtr.Zero;
            }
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
            const int maxBytes = 32 * 1024 * 1024;
            int capacity = 128 * 1024;
            byte[] buffer = Array.Empty<byte>();
            nint written = 0;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                buffer = new byte[capacity];
                GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    written = RustNativeCore.spanky_get_process_snapshot_utf8(
                        pinned.AddrOfPinnedObject(), (nuint)buffer.Length, mode);
                }
                finally
                {
                    pinned.Free();
                }
                if (written > 0 && written <= buffer.Length)
                    break;
                if (written >= 0 || written == nint.MinValue)
                    throw new InvalidOperationException($"Native process snapshot fill failed: {written}.");
                long needed = -(long)written;
                if (needed <= 0 || needed > maxBytes)
                    throw new InvalidOperationException($"Native process snapshot fill failed: {written}.");
                capacity = (int)needed;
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
