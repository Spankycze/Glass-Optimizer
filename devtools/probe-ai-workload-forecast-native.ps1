param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 100000,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$servicePath = Join-Path $root 'src\SpankyhoOptimizer\Services\AiWorkloadForecastService.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.AiWorkloadForecast.cs'
$source = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services
{
    public static class AtomicFileService
    {
        public static void WriteAllBytesAtomic(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);
    }

    public static class LogService
    {
        public static void Info(string category, string message) { }
    }

    public static partial class RustNativeCore
    {
        private const string DllName = @"__NATIVE_PATH__";
        private static bool _available = true;
        internal static bool ForceManaged;
        internal static bool IsAvailable => !ForceManaged && _available;
        internal static uint Version => spanky_native_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint spanky_native_version();
    }
}
'@

$source = $source.Replace('__NATIVE_PATH__', $NativePath.Replace('"', '""'))
foreach ($path in @($nativeFacadePath, $servicePath))
{
    $body = Get-Content -LiteralPath $path -Raw
    $body = [regex]::Replace($body, '(?m)^using [^\r\n]+;\r?\n', '')
    $body = $body.Replace('namespace SpankyhoOptimizer.Services;', '')
    $source += "`nnamespace SpankyhoOptimizer.Services`n{`n" + $body + "`n}`n"
}

$source += @'

namespace SpankyhoOptimizer.Services
{
    internal readonly record struct ForecastState(double[] Active, double[] Game, int[] Count);

    public static class AiWorkloadForecastProbe
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly DateTime Epoch = new(2026, 10, 26, 0, 0, 0, DateTimeKind.Local);
        private static readonly double[] Probabilities =
        {
            -0.0, 0.0, double.Epsilon, 0.1, 0.3, 0.5, 0.6, 0.69,
            0.7, 0.7000000000000001, 0.72, 0.9, 1.0
        };
        private static readonly int[] Counts =
        {
            0, 1, 29, 30, 31, 32, 100, 1000, int.MaxValue
        };

        public static uint Abi()
        {
            if (Marshal.SizeOf<RustNativeCore.AiWorkloadForecastStatistics>() != 24)
                throw new InvalidOperationException("Workload forecast statistics layout mismatch.");
            uint abi = RustNativeCore.Version;
            if (abi < 0x000D4800)
                throw new InvalidOperationException($"Native ABI 0x{abi:X8} is below 0x000D4800.");
            RustNativeCore.ForceManaged = false;
            using var handle = RustNativeCore.CreateAiWorkloadForecast()
                ?? throw new InvalidOperationException("Native workload forecast handle was not created.");
            var state = new ForecastState(
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                new int[RustNativeCore.AiWorkloadForecastBuckets]);
            if (!RustNativeCore.LoadAiWorkloadForecast(handle, state.Active, state.Game, state.Count) ||
                !RustNativeCore.AddAiWorkloadForecast(handle, 0, true, true) ||
                !RustNativeCore.TryAiWorkloadForecastExpectsActivitySoon(handle, 0, 1, out _) ||
                !RustNativeCore.TryAiWorkloadForecastStatistics(handle, out _) ||
                !RustNativeCore.TryReadAiWorkloadForecastState(handle, out _, out _, out _))
                throw new InvalidOperationException("Native workload forecast exports are not wired.");
            return abi;
        }

        public static string Verify(int scenarios, int rounds)
        {
            if (scenarios < 1 || rounds < 1)
                throw new ArgumentOutOfRangeException(nameof(scenarios));
            string directory = Path.Combine(Path.GetTempPath(), "spanky-ai-forecast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "forecast.json");
            int diffs = 0;
            long comparedAdds = 0;
            long comparedQueries = 0;
            try
            {
                RustNativeCore.ForceManaged = true;
                string managedSmoke = AiWorkloadForecastService.RunFunctionalSmoke();
                RustNativeCore.ForceManaged = false;
                string nativeSmoke = AiWorkloadForecastService.RunFunctionalSmoke();
                if (managedSmoke != nativeSmoke)
                    throw new InvalidOperationException("Functional smoke differs between managed and native forecast.");

                int invalidModels = VerifyInvalidPersistedModels(directory, path);
                VerifyInvalidNativeInputs();
                Random random = new(17112);
                for (int scenario = 0; scenario < scenarios; scenario++)
                {
                    ForecastState initial = RandomState(random, scenario);
                    WriteState(path, initial);
                    RustNativeCore.ForceManaged = true;
                    var managed = new AiWorkloadForecastService(path);
                    RustNativeCore.ForceManaged = false;
                    var native = new AiWorkloadForecastService(path);
                    try
                    {
                        int operations = random.Next(32, 129);
                        for (int operation = 0; operation < operations; operation++)
                        {
                            int bucket = random.Next(RustNativeCore.AiWorkloadForecastBuckets);
                            DateTime local = Epoch.AddDays(bucket / 24).AddHours(bucket % 24);
                            bool active = random.Next(2) == 1;
                            bool game = random.Next(2) == 1;
                            managed.Add(local, active, game);
                            native.Add(local, active, game);
                            comparedAdds++;
                            bool managedExpects = managed.ExpectsActivitySoon(local);
                            bool nativeExpects = native.ExpectsActivitySoon(local);
                            if (managedExpects != nativeExpects)
                            {
                                int currentBucket = ((int)local.DayOfWeek * 24) + local.Hour;
                                DateTime nextLocal = local.AddHours(1);
                                int nextBucket = ((int)nextLocal.DayOfWeek * 24) + nextLocal.Hour;
                                ForecastState queryState = ReadNativeState(native);
                                Console.WriteLine($"AI_FORECAST_DETAIL scenario={scenario} operation={operation} current={currentBucket} next={nextBucket} managedExpects={managedExpects} nativeExpects={nativeExpects} currentActive={queryState.Active[currentBucket]:R} currentGame={queryState.Game[currentBucket]:R} currentCount={queryState.Count[currentBucket]} nextActive={queryState.Active[nextBucket]:R} nextGame={queryState.Game[nextBucket]:R} nextCount={queryState.Count[nextBucket]}");
                                ReportDifference(ref diffs, scenario, "expects", managed, native);
                                break;
                            }
                            comparedQueries++;
                            if ((operation & 15) == 0)
                            {
                                var managedStats = managed.GetStatistics();
                                var nativeStats = native.GetStatistics();
                                if (!SameStatistics(managedStats, nativeStats) &&
                                    ReportDifference(ref diffs, scenario, "statistics", managed, native))
                                    break;
                            }
                        }

                        ForecastState managedState = ReadManagedState(managed);
                        ForecastState nativeState = ReadNativeState(native);
                        if (!SameState(managedState, nativeState) &&
                            ReportDifference(ref diffs, scenario, "state", managed, native))
                            break;
                        managed.Persist();
                        byte[] managedJson = File.ReadAllBytes(path);
                        native.Persist();
                        byte[] nativeJson = File.ReadAllBytes(path);
                        if (!managedJson.SequenceEqual(nativeJson) &&
                            ReportDifference(ref diffs, scenario, "persisted-json", managed, native))
                            break;
                    }
                    finally
                    {
                        DisposeService(managed);
                        DisposeService(native);
                    }
                    if (diffs > 0)
                        break;
                }

                Measure(5000, false);
                Measure(5000, true);
                var managedTimes = new List<double>();
                var nativeTimes = new List<double>();
                long managedBytes = 0;
                long nativeBytes = 0;
                long managedChecksum = 0;
                long nativeChecksum = 0;
                for (int repeat = 0; repeat < 5; repeat++)
                {
                    if ((repeat & 1) == 0)
                    {
                        var managed = Measure(rounds, false);
                        managedTimes.Add(managed.Ms);
                        managedBytes = managed.Bytes;
                        managedChecksum ^= managed.Checksum;
                        var native = Measure(rounds, true);
                        nativeTimes.Add(native.Ms);
                        nativeBytes = native.Bytes;
                        nativeChecksum ^= native.Checksum;
                    }
                    else
                    {
                        var native = Measure(rounds, true);
                        nativeTimes.Add(native.Ms);
                        nativeBytes = native.Bytes;
                        nativeChecksum ^= native.Checksum;
                        var managed = Measure(rounds, false);
                        managedTimes.Add(managed.Ms);
                        managedBytes = managed.Bytes;
                        managedChecksum ^= managed.Checksum;
                    }
                }
                if (managedChecksum != nativeChecksum)
                    throw new InvalidOperationException($"Benchmark checksum differs: managed={managedChecksum} native={nativeChecksum}.");
                managedTimes.Sort();
                nativeTimes.Sort();
                return $"scenarios={scenarios} addsCompared={comparedAdds} queriesCompared={comparedQueries} diffs={diffs} invalidModels={invalidModels} invalidNativeInputs=true smokeManaged=true smokeNative=true rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={nativeChecksum}";
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static int VerifyInvalidPersistedModels(string directory, string path)
        {
            var valid = new ForecastState(
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                new int[RustNativeCore.AiWorkloadForecastBuckets]);
            var cases = new List<ForecastState>
            {
                valid with { Active = valid.Active.Take(167).ToArray() },
                valid with { Game = valid.Game.Concat(new[] { 0.0 }).ToArray() },
                valid with { Count = valid.Count.Take(167).ToArray() },
                valid with { Active = Replace(valid.Active, 0, -0.1) },
                valid with { Active = Replace(valid.Active, 0, 1.1) },
                valid with { Game = Replace(valid.Game, 0, -0.1) },
                valid with { Game = Replace(valid.Game, 0, 1.1) },
                valid with { Count = Replace(valid.Count, 0, -1) }
            };
            foreach (ForecastState state in cases)
            {
                WriteState(path, state);
                RustNativeCore.ForceManaged = true;
                var managed = new AiWorkloadForecastService(path);
                RustNativeCore.ForceManaged = false;
                var native = new AiWorkloadForecastService(path);
                try
                {
                    var empty = new ForecastState(
                        Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                        Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                        new int[RustNativeCore.AiWorkloadForecastBuckets]);
                    if (!SameState(empty, ReadManagedState(managed)) ||
                        !SameState(empty, ReadNativeState(native)))
                        throw new InvalidOperationException("Corrupt persisted forecast was accepted.");
                }
                finally
                {
                    DisposeService(managed);
                    DisposeService(native);
                }
            }
            return cases.Count;
        }

        private static void VerifyInvalidNativeInputs()
        {
            RustNativeCore.ForceManaged = false;
            using var handle = RustNativeCore.CreateAiWorkloadForecast()
                ?? throw new InvalidOperationException("Native workload forecast handle was not created.");
            var state = new ForecastState(
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                new int[RustNativeCore.AiWorkloadForecastBuckets]);
            if (!RustNativeCore.LoadAiWorkloadForecast(handle, state.Active, state.Game, state.Count))
                throw new InvalidOperationException("Valid native forecast state was rejected.");
            for (int i = 0; i < 30; i++)
                if (!RustNativeCore.AddAiWorkloadForecast(handle, 0, true, true))
                    throw new InvalidOperationException("Valid native forecast sample was rejected.");
            if (!RustNativeCore.TryReadAiWorkloadForecastState(handle, out var beforeActive, out var beforeGame, out var beforeCount))
                throw new InvalidOperationException("Native forecast state could not be read.");
            var before = new ForecastState(beforeActive, beforeGame, beforeCount);
            var invalid = new ForecastState(
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                Enumerable.Repeat(0.0, RustNativeCore.AiWorkloadForecastBuckets).ToArray(),
                new int[RustNativeCore.AiWorkloadForecastBuckets]);
            invalid.Active[0] = double.NaN;
            if (RustNativeCore.LoadAiWorkloadForecast(handle, invalid.Active, invalid.Game, invalid.Count))
                throw new InvalidOperationException("NaN forecast state was accepted.");
            invalid.Active[0] = double.PositiveInfinity;
            if (RustNativeCore.LoadAiWorkloadForecast(handle, invalid.Active, invalid.Game, invalid.Count))
                throw new InvalidOperationException("Infinite forecast state was accepted.");
            invalid.Active[0] = 0.0;
            invalid.Game[0] = -0.1;
            if (RustNativeCore.LoadAiWorkloadForecast(handle, invalid.Active, invalid.Game, invalid.Count))
                throw new InvalidOperationException("Out-of-range forecast state was accepted.");
            invalid.Game[0] = 0.0;
            invalid.Count[0] = -1;
            if (RustNativeCore.LoadAiWorkloadForecast(handle, invalid.Active, invalid.Game, invalid.Count))
                throw new InvalidOperationException("Negative forecast count was accepted.");
            if (RustNativeCore.LoadAiWorkloadForecast(handle, invalid.Active.Take(167).ToArray(), invalid.Game, invalid.Count) ||
                RustNativeCore.AddAiWorkloadForecast(handle, -1, true, true) ||
                RustNativeCore.AddAiWorkloadForecast(handle, 168, true, true) ||
                RustNativeCore.TryAiWorkloadForecastExpectsActivitySoon(handle, -1, 0, out _) ||
                RustNativeCore.TryAiWorkloadForecastExpectsActivitySoon(handle, 0, 168, out _))
                throw new InvalidOperationException("Invalid native forecast input was accepted.");
            if (!RustNativeCore.TryReadAiWorkloadForecastState(handle, out var afterActive, out var afterGame, out var afterCount) ||
                !SameState(before, new ForecastState(afterActive, afterGame, afterCount)))
                throw new InvalidOperationException("Rejected native input mutated forecast state.");
        }

        private static ForecastState RandomState(Random random, int scenario)
        {
            var state = new ForecastState(
                Enumerable.Range(0, RustNativeCore.AiWorkloadForecastBuckets)
                    .Select(_ => Probabilities[random.Next(Probabilities.Length)]).ToArray(),
                Enumerable.Range(0, RustNativeCore.AiWorkloadForecastBuckets)
                    .Select(_ => Probabilities[random.Next(Probabilities.Length)]).ToArray(),
                Enumerable.Range(0, RustNativeCore.AiWorkloadForecastBuckets)
                    .Select(_ => random.Next(4) == 0 ? Counts[random.Next(Counts.Length)] : random.Next(0, 201)).ToArray());
            if ((scenario & 63) == 0)
            {
                state.Active[0] = 0.70;
                state.Game[0] = 0.0;
                state.Count[0] = 30;
                state.Active[1] = 0.72;
                state.Game[1] = 0.0;
                state.Count[1] = 30;
                state.Active[2] = 0.70;
                state.Game[2] = 0.0;
                state.Count[2] = 100;
            }
            return state;
        }

        private static (double Ms, long Bytes, long Checksum) Measure(int rounds, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            var service = new AiWorkloadForecastService(null);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            long checksum = 0;
            for (int i = 0; i < rounds; i++)
            {
                int bucket = i % RustNativeCore.AiWorkloadForecastBuckets;
                DateTime local = Epoch.AddDays(bucket / 24).AddHours(bucket % 24);
                bool game = i % 11 == 0;
                bool active = game || i % 3 != 0;
                service.Add(local, active, game);
                if ((i & 15) == 0)
                    checksum += service.ExpectsActivitySoon(local) ? 1 : 0;
                if ((i & 255) == 0)
                {
                    var stats = service.GetStatistics();
                    checksum += stats.LearnedHours + stats.BusyHours + stats.QuietHours;
                }
            }
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            checksum ^= ReadManagedState(service).Count[0];
            if (native)
            {
                var state = ReadNativeState(service);
                checksum ^= state.Count[0];
            }
            DisposeService(service);
            return (elapsed, bytes, checksum);
        }

        private static bool ReportDifference(ref int diffs, int scenario, string field,
            AiWorkloadForecastService managed, AiWorkloadForecastService native)
        {
            Console.WriteLine($"AI_FORECAST_DIFF scenario={scenario} field={field} managedStats={managed.GetStatistics()} nativeStats={native.GetStatistics()}");
            diffs++;
            return true;
        }

        private static ForecastState ReadManagedState(AiWorkloadForecastService service)
        {
            return new ForecastState(
                (double[])typeof(AiWorkloadForecastService).GetField("_active", Fields)!.GetValue(service)!,
                (double[])typeof(AiWorkloadForecastService).GetField("_game", Fields)!.GetValue(service)!,
                (int[])typeof(AiWorkloadForecastService).GetField("_count", Fields)!.GetValue(service)!);
        }

        private static ForecastState ReadNativeState(AiWorkloadForecastService service)
        {
            var handle = (RustNativeCore.AiWorkloadForecastHandle?)typeof(AiWorkloadForecastService)
                .GetField("_native", Fields)!.GetValue(service);
            if (handle is null || !RustNativeCore.TryReadAiWorkloadForecastState(
                    handle, out double[] active, out double[] game, out int[] count))
                throw new InvalidOperationException("Native forecast state is unavailable.");
            return new ForecastState(active, game, count);
        }

        private static void DisposeService(AiWorkloadForecastService service)
        {
            var handle = (RustNativeCore.AiWorkloadForecastHandle?)typeof(AiWorkloadForecastService)
                .GetField("_native", Fields)!.GetValue(service);
            handle?.Dispose();
        }

        private static bool SameState(ForecastState left, ForecastState right)
        {
            return SameDoubles(left.Active, right.Active) && SameDoubles(left.Game, right.Game) &&
                left.Count.SequenceEqual(right.Count);
        }

        private static bool SameDoubles(double[] left, double[] right)
        {
            return left.Length == right.Length && left.Zip(right).All(pair =>
                BitConverter.DoubleToInt64Bits(pair.First) == BitConverter.DoubleToInt64Bits(pair.Second));
        }

        private static bool SameStatistics(
            (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity) left,
            (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity) right)
        {
            return left.LearnedHours == right.LearnedHours && left.BusyHours == right.BusyHours &&
                left.QuietHours == right.QuietHours &&
                BitConverter.DoubleToInt64Bits(left.AvgActivity) == BitConverter.DoubleToInt64Bits(right.AvgActivity);
        }

        private static double[] Replace(double[] source, int index, double value)
        {
            var result = (double[])source.Clone();
            result[index] = value;
            return result;
        }

        private static int[] Replace(int[] source, int index, int value)
        {
            var result = (int[])source.Clone();
            result[index] = value;
            return result;
        }

        private static void WriteState(string path, ForecastState state)
        {
            File.WriteAllText(path, "{\"Active\":[" +
                string.Join(",", state.Active.Select(value => value.ToString("R", CultureInfo.InvariantCulture))) +
                "],\"Game\":[" +
                string.Join(",", state.Game.Select(value => value.ToString("R", CultureInfo.InvariantCulture))) +
                "],\"Count\":[" + string.Join(",", state.Count) + "]}");
        }
    }
}
'@

$dllLiteral = [regex]::Match($source, 'private const string DllName = @"([^"]*)";')
if (-not $dllLiteral.Success -or $dllLiteral.Groups[1].Value -ne $NativePath) {
    throw "Native DLL literal does not match the requested path."
}
Add-Type -Language CSharp -TypeDefinition $source
$abi = [SpankyhoOptimizer.Services.AiWorkloadForecastProbe]::Abi()
if ($abi -lt 0x000D4800) { throw "Native ABI 0x$('{0:X8}' -f $abi) is below 0x000D4800." }
$result = [SpankyhoOptimizer.Services.AiWorkloadForecastProbe]::Verify($Scenarios, $Rounds)
if ($result -match 'diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"AI_WORKLOAD_FORECAST_NATIVE_OK $result"
