param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 100000,
    [int]$Samples = 7,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$servicePath = Join-Path $root 'src\SpankyhoOptimizer\Services\AdaptiveProcessSampleMetricWindow.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.AdaptiveProcessSampleMetricWindow.cs'
$source = @'
#nullable enable
using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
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

        [DllImport(DllName, EntryPoint = "spanky_adaptive_process_sample_metric_window_add", CallingConvention = CallingConvention.Cdecl)]
        private static extern int probe_metric_add(IntPtr handle, double wallMs, long allocatedB,
            int processCount, int threadCount, int nativeNameReads, int reusedNames,
            int nativeWorkingSetReads, int cacheHits, byte refreshed, int duplicates,
            int cpuReads, int cpuDenied, int cpuSkipped);

        [DllImport(DllName, EntryPoint = "spanky_adaptive_process_sample_metric_window_read", CallingConvention = CallingConvention.Cdecl)]
        private static extern int probe_metric_read(IntPtr handle, out AdaptiveProcessSampleMetricSnapshot snapshot);

        [DllImport(DllName, EntryPoint = "spanky_adaptive_process_sample_metric_window_take_and_reset", CallingConvention = CallingConvention.Cdecl)]
        private static extern int probe_metric_take(IntPtr handle, out AdaptiveProcessSampleMetricSnapshot snapshot);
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
    public static class AdaptiveProcessSampleMetricProbe
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly double[] Walls =
        {
            -0.0, 0.0, double.Epsilon, 0.1, 1.0 / 3.0, 2.5, 1000.0,
            double.MaxValue / 2.0, double.MaxValue
        };
        private static readonly long[] LargeValues = { 0, 1, 17, int.MaxValue, long.MaxValue };

        public static uint Abi()
        {
            if (Marshal.SizeOf<RustNativeCore.AdaptiveProcessSampleMetricSnapshot>() != 152)
                throw new InvalidOperationException("Metric snapshot layout is not 152 bytes.");
            uint abi = RustNativeCore.Version;
            if (abi < RustNativeCore.AdaptiveProcessSampleMetricWindowAbi)
                throw new InvalidOperationException($"Native ABI 0x{abi:X8} is below 0x{RustNativeCore.AdaptiveProcessSampleMetricWindowAbi:X8}.");
            RustNativeCore.ForceManaged = false;
            using var handle = RustNativeCore.CreateAdaptiveProcessSampleMetricWindow()
                ?? throw new InvalidOperationException("Native metric window handle was not created.");
            if (!RustNativeCore.AddAdaptiveProcessSampleMetric(handle, 1, 2, 3, 4, 5, 6, 7, 8, true) .Equals(RustNativeCore.AdaptiveProcessSampleMetricAddResult.Added))
                throw new InvalidOperationException("Native metric add export is not wired.");
            return abi;
        }

        public static string Verify(int scenarios, int rounds, int samples)
        {
            if (scenarios < 1 || rounds < 1 || samples < 1)
                throw new ArgumentOutOfRangeException(nameof(scenarios));
            RustNativeCore.ForceManaged = true;
            RunSmoke(false);
            RustNativeCore.ForceManaged = false;
            RunSmoke(true);

            VerifyBoundaries();
            VerifyNullHandles();
            VerifyFallbacks();
            Random random = new(1134900);
            long comparedAdds = 0;
            long comparedReads = 0;
            for (int scenario = 0; scenario < scenarios; scenario++)
            {
                using var managed = new AdaptiveProcessSampleMetricWindow(false);
                using var native = new AdaptiveProcessSampleMetricWindow(true);
                if (!native.IsNative)
                    throw new InvalidOperationException("Native metric window unexpectedly fell back.");
                int operations = random.Next(16, 129);
                for (int operation = 0; operation < operations; operation++)
                {
                    if ((operation & 15) == 15 && random.Next(4) == 0)
                    {
                        var left = managed.TakeAndReset();
                        var right = native.TakeAndReset();
                        RequireSame(scenario, operation, "take", left, right);
                        comparedReads++;
                    }
                    else
                    {
                        var sample = RandomSample(random, operation);
                        managed.Add(sample.Wall, sample.Allocated, sample.Processes, sample.Threads,
                            sample.Names, sample.Reused, sample.WorkingSet, sample.Cache, sample.Refreshed,
                            sample.Duplicates, sample.CpuReads, sample.CpuDenied, sample.CpuSkipped);
                        native.Add(sample.Wall, sample.Allocated, sample.Processes, sample.Threads,
                            sample.Names, sample.Reused, sample.WorkingSet, sample.Cache, sample.Refreshed,
                            sample.Duplicates, sample.CpuReads, sample.CpuDenied, sample.CpuSkipped);
                        comparedAdds++;
                        if ((operation & 7) == 0)
                        {
                            RequireSame(scenario, operation, "read", managed.Read(), native.Read());
                            comparedReads++;
                        }
                    }
                }
                RequireSame(scenario, operations, "final-read", managed.Read(), native.Read());
                RequireSame(scenario, operations, "final-take", managed.TakeAndReset(), native.TakeAndReset());
                RequireSame(scenario, operations, "empty-read", managed.Read(), native.Read());
                comparedReads += 3;
            }

            var benchmark = Benchmark(rounds, samples);
            return $"scenarios={scenarios} adds={comparedAdds} reads={comparedReads} diffs=0 " +
                $"invalidInputs=19 boundaryValues={Walls.Length * LargeValues.Length * 2} nullGuards=4 " +
                $"fallbacks=3 managedMedianMs={benchmark.ManagedMs:0.###} nativeMedianMs={benchmark.NativeMs:0.###} " +
                $"ratio={benchmark.NativeMs / benchmark.ManagedMs:0.###} managedAllocB={benchmark.ManagedAllocated} nativeAllocB={benchmark.NativeAllocated}";
        }

        private static string RunSmoke(bool useNative)
        {
            string method = typeof(AdaptiveProcessSampleMetricWindow).GetMethod(
                "RunFunctionalSmoke", Methods, null, new[] { typeof(bool) }, null)!
                .Invoke(null, new object[] { useNative })!.ToString()!;
            string expected = useNative ? "mode=native activeNative=True" : "mode=managed activeNative=False";
            if (!method.Contains(expected))
                throw new InvalidOperationException("Metric smoke ran in the wrong mode.");
            return method;
        }

        private static void VerifyBoundaries()
        {
            using var managed = new AdaptiveProcessSampleMetricWindow(false);
            using var native = new AdaptiveProcessSampleMetricWindow(true);
            RequireSame(0, 0, "empty", managed.Read(), native.Read());
            foreach (double wall in Walls)
            {
                foreach (long large in LargeValues)
                {
                    managed.Add(wall, large, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue,
                        int.MaxValue, int.MaxValue, true, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
                    native.Add(wall, large, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue,
                        int.MaxValue, int.MaxValue, true, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
                    RequireSame(0, 0, "boundary-read", managed.Read(), native.Read());
                }
            }
            RequireSame(0, 0, "boundary-take", managed.TakeAndReset(), native.TakeAndReset());

            var invalid = new (double Wall, long Allocated)[]
            {
                (double.NaN, 0), (double.PositiveInfinity, 0), (double.NegativeInfinity, 0),
                (-double.Epsilon, 0), (0, -1), (0, long.MinValue)
            };
            foreach (var value in invalid)
            {
                managed.Add(value.Wall, value.Allocated, 1, 1, 1, 1, 1, 1, false);
                native.Add(value.Wall, value.Allocated, 1, 1, 1, 1, 1, 1, false);
            }
            int[] negatives = { -1, int.MinValue };
            foreach (int negative in negatives)
            {
                for (int field = 0; field < 6; field++)
                {
                    managed.Add(1, 1, field == 0 ? negative : 1, field == 1 ? negative : 1,
                        field == 2 ? negative : 1, field == 3 ? negative : 1,
                        field == 4 ? negative : 1, field == 5 ? negative : 1, false,
                        field == 0 ? negative : 0, field == 1 ? negative : 0,
                        field == 2 ? negative : 0, field == 3 ? negative : 0);
                    native.Add(1, 1, field == 0 ? negative : 1, field == 1 ? negative : 1,
                        field == 2 ? negative : 1, field == 3 ? negative : 1,
                        field == 4 ? negative : 1, field == 5 ? negative : 1, false,
                        field == 0 ? negative : 0, field == 1 ? negative : 0,
                        field == 2 ? negative : 0, field == 3 ? negative : 0);
                }
            }
            RequireSame(0, 0, "invalid-state", managed.Read(), native.Read());

            var handle = NativeHandle(native);
            var add = typeof(RustNativeCore).GetMethod("spanky_adaptive_process_sample_metric_window_add", Methods)!;
            object?[] arguments = { handle, 1.0, 1L, 1, 1, 1, 1, 1, 1, (byte)2, 0, 0, 0, 0 };
            if ((int)add.Invoke(null, arguments)! != 0)
                throw new InvalidOperationException("Native accepted refreshed outside 0..1.");
            RequireSame(0, 0, "native-invalid-flag", managed.Read(), native.Read());
        }

        private static void VerifyNullHandles()
        {
            var destroy = typeof(RustNativeCore).GetMethod("spanky_adaptive_process_sample_metric_window_destroy", Methods)!;
            destroy.Invoke(null, new object[] { IntPtr.Zero });
            var add = typeof(RustNativeCore).GetMethod("probe_metric_add", Methods)!;
            object?[] addArguments = { IntPtr.Zero, 1.0, 1L, 1, 1, 1, 1, 1, 1, (byte)0, 0, 0, 0, 0 };
            if ((int)add.Invoke(null, addArguments)! != 0)
                throw new InvalidOperationException("Native add accepted a null handle.");
            foreach (string name in new[] { "probe_metric_read", "probe_metric_take" })
            {
                var method = typeof(RustNativeCore).GetMethod(name, Methods)!;
                object?[] arguments = { null, Activator.CreateInstance(typeof(RustNativeCore.AdaptiveProcessSampleMetricSnapshot)) };
                if ((int)method.Invoke(null, arguments)! != 0)
                    throw new InvalidOperationException($"Native {name} accepted a null handle.");
            }
        }

        private static void VerifyFallbacks()
        {
            RustNativeCore.ForceManaged = true;
            using var unavailable = new AdaptiveProcessSampleMetricWindow(true);
            if (unavailable.IsNative)
                throw new InvalidOperationException("Unavailable native facade created a handle.");
            unavailable.Add(1, 1, 1, 1, 1, 1, 1, 1, false);
            RustNativeCore.ForceManaged = false;

            using var addFallback = new AdaptiveProcessSampleMetricWindow(true);
            Add(addFallback, 10, 100);
            NativeHandle(addFallback).Dispose();
            Add(addFallback, 2, 20);
            using var expectedAdd = new AdaptiveProcessSampleMetricWindow(false);
            Add(expectedAdd, 2, 20);
            if (addFallback.IsNative)
                throw new InvalidOperationException("Add failure did not release native state.");
            RequireSame(0, 0, "add-fallback", expectedAdd.Read(), addFallback.Read());

            using var readFallback = new AdaptiveProcessSampleMetricWindow(true);
            Add(readFallback, 10, 100);
            NativeHandle(readFallback).Dispose();
            Add(readFallback, 2, 20);
            if (readFallback.IsNative || readFallback.Read().Scans != 1)
                throw new InvalidOperationException("Read failure did not reset native state.");

            using var takeFallback = new AdaptiveProcessSampleMetricWindow(true);
            Add(takeFallback, 10, 100);
            NativeHandle(takeFallback).Dispose();
            var taken = takeFallback.TakeAndReset();
            if (takeFallback.IsNative || taken.Scans != 0 || takeFallback.Count != 0)
                throw new InvalidOperationException($"Take failure did not reset native state: native={takeFallback.IsNative} taken={taken} count={takeFallback.Count}.");
        }

        private static (double ManagedMs, double NativeMs, long ManagedAllocated, long NativeAllocated) Benchmark(int rounds, int samples)
        {
            using var managed = new AdaptiveProcessSampleMetricWindow(false);
            using var native = new AdaptiveProcessSampleMetricWindow(true);
            for (int i = 0; i < 20000; i++)
            {
                Add(managed, 2.5, 50);
                Add(native, 2.5, 50);
            }
            managed.TakeAndReset();
            native.TakeAndReset();
            double[] managedTimes = new double[samples];
            double[] nativeTimes = new double[samples];
            long managedAllocated = 0;
            long nativeAllocated = 0;
            for (int sample = 0; sample < samples; sample++)
            {
                if ((sample & 1) == 0)
                {
                    (managedTimes[sample], managedAllocated) = Measure(managed, rounds);
                    (nativeTimes[sample], nativeAllocated) = Measure(native, rounds);
                }
                else
                {
                    (nativeTimes[sample], nativeAllocated) = Measure(native, rounds);
                    (managedTimes[sample], managedAllocated) = Measure(managed, rounds);
                }
            }
            Array.Sort(managedTimes);
            Array.Sort(nativeTimes);
            return (managedTimes[samples / 2], nativeTimes[samples / 2], managedAllocated, nativeAllocated);
        }

        private static (double Ms, long Allocated) Measure(AdaptiveProcessSampleMetricWindow window, int rounds)
        {
            window.TakeAndReset();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < rounds; i++)
                Add(window, 2.5, 50);
            var snapshot = window.TakeAndReset();
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (snapshot.Scans != rounds || snapshot.NativeCpuReadAttempts != rounds * 140L)
                throw new InvalidOperationException("Benchmark window lost samples.");
            return (elapsed, allocated);
        }

        private static void Add(AdaptiveProcessSampleMetricWindow window, double wall, long allocated) =>
            window.Add(wall, allocated, 180, 360, 45, 135, 1, 4, true, 0, 140, 35, 90);

        private static RustNativeCore.AdaptiveProcessSampleMetricWindowHandle NativeHandle(AdaptiveProcessSampleMetricWindow window) =>
            (RustNativeCore.AdaptiveProcessSampleMetricWindowHandle)typeof(AdaptiveProcessSampleMetricWindow)
                .GetField("_native", Fields)!.GetValue(window)!;

        private static MetricSample RandomSample(Random random, int operation)
        {
            bool invalid = (operation % 23) == 22;
            int index = random.Next(Walls.Length);
            return new MetricSample(
                invalid ? -double.Epsilon : Walls[index],
                invalid ? -1 : LargeValues[random.Next(LargeValues.Length)],
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 100000),
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000),
                random.Next(2) == 1,
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000),
                invalid ? -1 : random.Next(0, 10000));
        }

        private static void RequireSame(int scenario, int operation, string phase,
            AdaptiveProcessSampleMetricWindow.Snapshot managed,
            AdaptiveProcessSampleMetricWindow.Snapshot native)
        {
            if (managed.Scans != native.Scans || managed.MaxAllocatedB != native.MaxAllocatedB ||
                managed.MaxProcesses != native.MaxProcesses || managed.MaxThreads != native.MaxThreads ||
                managed.NativeNameReads != native.NativeNameReads || managed.ReusedNames != native.ReusedNames ||
                managed.NativeWorkingSetReads != native.NativeWorkingSetReads ||
                managed.WorkingSetCacheHits != native.WorkingSetCacheHits ||
                managed.WorkingSetRefreshes != native.WorkingSetRefreshes ||
                managed.DuplicateCandidatesSkipped != native.DuplicateCandidatesSkipped ||
                managed.NativeCpuReadAttempts != native.NativeCpuReadAttempts ||
                managed.CpuAccessDenied != native.CpuAccessDenied ||
                managed.SuppressedDeniedCpuReads != native.SuppressedDeniedCpuReads ||
                !SameDouble(managed.MeanMs, native.MeanMs) || !SameDouble(managed.MinMs, native.MinMs) ||
                !SameDouble(managed.MaxMs, native.MaxMs) ||
                !SameDouble(managed.MeanAllocatedB, native.MeanAllocatedB) ||
                !SameDouble(managed.MeanProcesses, native.MeanProcesses) ||
                !SameDouble(managed.MeanThreads, native.MeanThreads))
                throw new InvalidOperationException($"Metric parity mismatch scenario={scenario} operation={operation} phase={phase} managed={managed} native={native}");
        }

        private static bool SameDouble(double left, double right) =>
            BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);

        private readonly record struct MetricSample(
            double Wall, long Allocated, int Processes, int Threads, int Names, int Reused,
            int WorkingSet, int Cache, bool Refreshed, int Duplicates,
            int CpuReads, int CpuDenied, int CpuSkipped);
    }
}
'@

$dllLiteral = [regex]::Match($source, 'private const string DllName = @"([^"]*)";')
if (-not $dllLiteral.Success -or $dllLiteral.Groups[1].Value -ne $NativePath) {
    throw "Native DLL literal does not match the requested path."
}
Add-Type -Language CSharp -TypeDefinition $source
$abi = [SpankyhoOptimizer.Services.AdaptiveProcessSampleMetricProbe]::Abi()
$result = [SpankyhoOptimizer.Services.AdaptiveProcessSampleMetricProbe]::Verify($Scenarios, $Rounds, $Samples)
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"ADAPTIVE_PROCESS_SAMPLE_METRIC_NATIVE_OK $result"
