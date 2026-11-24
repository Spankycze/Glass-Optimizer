param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 3000,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$policyPath = Join-Path $root 'src\SpankyhoOptimizer\Services\AiProcessCpuEvidencePolicy.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.AiProcessCpuEvidence.cs'
$source = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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
    }
}
'@

$source = $source.Replace('__NATIVE_PATH__', $NativePath.Replace('"', '""'))
foreach ($path in @($nativeFacadePath, $policyPath))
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
            if (abi < 0x000D4600)
                throw new InvalidOperationException($"Native ABI 0x{abi:X8} is below 0x000D4600.");
            RustNativeCore.ForceManaged = false;
            if (!RustNativeCore.TryAiProcessCpuHasComparableCounter(
                    true, true, TimeSpan.Zero, TimeSpan.Zero, 1.0, 1, out _) ||
                !RustNativeCore.TryAiProcessCpuHasRepresentativeCoverage(8, 8, out _) ||
                !RustNativeCore.TryAiProcessCpuHasRepresentativeForegroundCoverage(8, 8, true, out _) ||
                !RustNativeCore.TryAiProcessCpuPercent(1, true, 0.0, 1.0, 1, out double? percent) ||
                percent != 0.0)
                throw new InvalidOperationException("Native process CPU evidence exports are not wired.");
            return abi;
        }

        public static string Verify(int scenarios, int rounds)
        {
            if (scenarios < 1 || rounds < 1)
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
            return $"scenarios={scenarios} countersCompared={countersCompared} coverageCompared={coverageCompared} percentsCompared={percentsCompared} diffs={diffs} processes={input.ProcessCount} comparable={input.ComparableCount} percentCalls={input.PercentCases.Length} rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={checksum}";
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
$result = [SpankyhoOptimizer.Services.AiProcessCpuEvidenceProbe]::Verify($Scenarios, $Rounds)
if ($result -match 'diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"AI_PROCESS_CPU_EVIDENCE_NATIVE_OK $result"
