param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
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
        internal static int ProbeVersion = 0x000D5700;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;

        internal static bool TryReadCpuSetCounts(out int count, out int groups, out int efficiencies)
        {
            count = groups = efficiencies = 0;
            return false;
        }

        internal static bool TryCreateHighResolutionWaitableTimer(out nint timer)
        {
            timer = 0;
            return false;
        }

        internal static bool TrySetWaitableTimer(nint timer, ref long dueTime) => false;
        internal static bool TryWaitWaitableTimer(nint timer, uint timeoutMs) => false;
        internal static bool TryCloseWaitableTimer(nint timer) => false;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AiSchedulerAutoEvidenceService.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiSchedulerEvidence.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

public static class AiSchedulerEvidenceProbe
{
    private static int _comparisons;
    private static int _boundaries;
    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private const long Frequency = 10_000_000;
    private const long LifetimeTicks = 20L * 60L * Frequency;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scheduler_admission", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_admission(int operation, byte a, double b, byte c,
        long d, long e, long f, int g);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scheduler_evidence", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_evidence(int operation, long capturedTicks, byte capturedKind,
        long nowTicks, byte nowKind, int cpuSetCount, int processorGroups, int efficiencyClasses,
        double wakeJitterP95Ms, int wakeSamples, byte highResolutionTimerAvailable,
        byte ownedOrRestoredReference);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_scheduler_percentile95", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_percentile(double[]? values, uint count, out double result);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiSchedulerEvidenceAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;
        SetFallback(false);

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios(false) + PolicyScenarios(true);
        int boundaries = Boundaries();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        int shortCircuits = ShortCircuits();
        SetFallback(false);
        return FormattableString.Invariant($"AI_SCHEDULER_EVIDENCE_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} shortCircuits={shortCircuits}");
    }

    private static int WrapperScenarios()
    {
        int scenarios = 0;
        double[] loads = Loads();
        bool[] flags = { false, true };
        foreach (bool enabled in flags)
        foreach (double load in loads)
        foreach (bool game in flags)
        {
            bool expected = ManagedEligible(enabled, load, game);
            Require(RustNativeCore.TrySchedulerEvidenceEligible(enabled, load, game, out bool actual), "eligible wrapper fell back");
            Compare(expected, actual, $"eligible enabled={enabled} load={load} game={game}");
            scenarios++;
        }

        foreach ((long queued, long started, long frequency) in FreshCases())
        {
            bool expected = ManagedFresh(queued, started, frequency);
            Require(RustNativeCore.TrySchedulerEvidenceFreshQueuedProbe(queued, started, frequency, out bool actual), "fresh wrapper fell back");
            Compare(expected, actual, $"fresh queued={queued} started={started} frequency={frequency}");
            scenarios++;
        }

        foreach (double load in loads)
        foreach (bool game in flags)
        foreach ((long last, long current, long frequency) in ProbeCases())
        foreach (int retries in new[] { -1, 0, 1, 2, 3, int.MaxValue })
        {
            bool expected = ManagedProbe(load, game, last, current, frequency, retries);
            Require(RustNativeCore.TrySchedulerEvidenceShouldProbe(load, game, last, current, frequency, retries, out bool actual), "probe wrapper fell back");
            Compare(expected, actual, $"probe load={load} game={game} last={last} current={current} frequency={frequency} retries={retries}");
            scenarios++;
        }

        foreach (double elapsed in BudgetCases())
        {
            bool expected = ManagedBudget(elapsed);
            Require(RustNativeCore.TrySchedulerEvidenceWithinWakeProbeBudget(elapsed, out bool actual), "budget wrapper fell back");
            Compare(expected, actual, $"budget elapsed={elapsed}");
            scenarios++;
            foreach (int samples in new[] { -1, 0, 15, 16, 17 })
            {
                bool bounded = ManagedBounded(samples, elapsed);
                Require(RustNativeCore.TrySchedulerEvidenceHasCompleteBoundedWakeEvidence(samples, elapsed, out bool boundedActual), "bounded wrapper fell back");
                Compare(bounded, boundedActual, $"bounded samples={samples} elapsed={elapsed}");
                scenarios++;
            }
        }

        foreach (DateTime captured in CapturedCases())
        foreach ((int cpu, int groups, int efficiencies) in CountCases())
        foreach (int samples in new[] { -1, 0, 15, 16, 17 })
        foreach (bool highResolution in flags)
        foreach (double p95 in P95Cases())
        {
            var evidence = new AiSchedulerAutoEvidenceService.Evidence(
                captured, cpu, groups, efficiencies, p95, samples, highResolution);
            bool complete = ManagedComplete(evidence);
            Require(RustNativeCore.TrySchedulerEvidenceHasCompleteNativeEvidence(
                captured, cpu, groups, efficiencies, p95, samples, highResolution, out bool completeActual), "complete wrapper fell back");
            Compare(complete, completeActual, $"complete captured={captured:O} cpu={cpu} groups={groups} eff={efficiencies} p95={p95} samples={samples} high={highResolution}");
            scenarios++;

            bool severe = ManagedSevere(evidence, Now);
            Require(RustNativeCore.TrySchedulerEvidenceSevereJitter(
                captured, Now, cpu, groups, efficiencies, p95, samples, highResolution, out bool severeActual), "severe wrapper fell back");
            Compare(severe, severeActual, $"severe captured={captured:O} cpu={cpu} groups={groups} eff={efficiencies} p95={p95} samples={samples} high={highResolution}");
            scenarios++;

            foreach (bool owned in flags)
            {
                bool defer = ManagedDefer(owned, evidence, Now);
                Require(RustNativeCore.TrySchedulerEvidenceShouldDeferNewPriorityTrial(
                    owned, captured, Now, cpu, groups, efficiencies, p95, samples, highResolution, out bool deferActual), "defer wrapper fell back");
                Compare(defer, deferActual, $"defer owned={owned} captured={captured:O} cpu={cpu} groups={groups} eff={efficiencies} p95={p95} samples={samples} high={highResolution}");
                scenarios++;
            }
        }

        foreach (double[] values in PercentileCases())
        {
            double expected = ManagedPercentile(values);
            Require(RustNativeCore.TrySchedulerEvidencePercentile95Sorted(values, out double actual), "percentile wrapper fell back");
            CompareDouble(expected, actual, $"percentile count={values.Length}");
            scenarios++;
        }
        return scenarios;
    }

    private static int PolicyScenarios(bool fallback)
    {
        SetFallback(fallback);
        int scenarios = 0;
        bool[] flags = { false, true };
        foreach (bool enabled in flags)
        foreach (double load in Loads())
        foreach (bool game in flags)
        {
            Compare(ManagedEligible(enabled, load, game), AiSchedulerAutoEvidenceService.IsEligible(enabled, load, game), $"policy eligible fallback={fallback}");
            scenarios++;
        }

        foreach ((long queued, long started, long frequency) in FreshCases())
        {
            Compare(ManagedFresh(queued, started, frequency), AiSchedulerAutoEvidenceService.IsFreshQueuedProbe(queued, started, frequency), $"policy fresh fallback={fallback}");
            scenarios++;
        }

        foreach (double load in Loads())
        foreach (bool game in flags)
        foreach ((long last, long current, long frequency) in ProbeCases())
        foreach (int retries in new[] { -1, 0, 1, 2, 3 })
        {
            Compare(ManagedProbe(load, game, last, current, frequency, retries), AiSchedulerAutoEvidenceService.ShouldProbe(load, game, last, current, frequency, retries), $"policy probe fallback={fallback}");
            scenarios++;
        }

        foreach (double elapsed in BudgetCases())
        {
            Compare(ManagedBudget(elapsed), AiSchedulerAutoEvidenceService.WithinWakeProbeBudget(elapsed), $"policy budget fallback={fallback}");
            scenarios++;
            foreach (int samples in new[] { 0, 15, 16, 17 })
            {
                Compare(ManagedBounded(samples, elapsed), AiSchedulerAutoEvidenceService.HasCompleteBoundedWakeEvidence(samples, elapsed), $"policy bounded fallback={fallback}");
                scenarios++;
            }
        }

        foreach (DateTime captured in CapturedCases())
        foreach ((int cpu, int groups, int efficiencies) in CountCases())
        foreach (int samples in new[] { 0, 15, 16, 17 })
        foreach (bool highResolution in flags)
        foreach (double p95 in P95Cases())
        {
            var evidence = new AiSchedulerAutoEvidenceService.Evidence(captured, cpu, groups, efficiencies, p95, samples, highResolution);
            Compare(ManagedComplete(evidence), AiSchedulerAutoEvidenceService.HasCompleteNativeEvidence(evidence), $"policy complete fallback={fallback}");
            Compare(ManagedSevere(evidence, Now), AiSchedulerAutoEvidenceService.SevereJitter(evidence, Now), $"policy severe fallback={fallback}");
            Compare(ManagedDefer(false, evidence, Now), AiSchedulerAutoEvidenceService.ShouldDeferNewPriorityTrial(false, evidence, Now), $"policy defer fallback={fallback}");
            Compare(ManagedDefer(true, evidence, Now), AiSchedulerAutoEvidenceService.ShouldDeferNewPriorityTrial(true, evidence, Now), $"policy owned fallback={fallback}");
            scenarios += 4;
        }

        foreach (double[] values in PercentileCases())
        {
            CompareDouble(ManagedPercentile(values), AiSchedulerAutoEvidenceService.Percentile95Sorted(values), $"policy percentile fallback={fallback}");
            scenarios++;
        }
        SetFallback(false);
        return scenarios;
    }

    private static int Boundaries()
    {
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.IsEligible(true, 25, false), "CPU lower bound");
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.IsEligible(true, 100, false), "CPU upper bound");
        _boundaries++;
        Compare(false, AiSchedulerAutoEvidenceService.IsEligible(true, BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(25) - 1), false), "CPU below lower bound");
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.IsFreshQueuedProbe(1, 1 + 2 * Frequency, Frequency), "queued delay upper bound");
        _boundaries++;
        Compare(false, AiSchedulerAutoEvidenceService.IsFreshQueuedProbe(1, 1 + 2 * Frequency + 1, Frequency), "queued delay above bound");
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.ShouldProbe(50, false, 1, 1 + 60 * Frequency, Frequency, 1), "retry cadence lower bound");
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.ShouldProbe(50, false, 1, 1 + 900 * Frequency, Frequency, 3), "full cadence lower bound");
        var lifetime = new AiSchedulerAutoEvidenceService.Evidence(Now - TimeSpan.FromMinutes(20), 1, 1, 1, 20, 16, true);
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.SevereJitter(lifetime, Now), "evidence lifetime upper bound");
        var stale = lifetime with { CapturedUtc = lifetime.CapturedUtc.AddTicks(-1) };
        _boundaries++;
        Compare(false, AiSchedulerAutoEvidenceService.SevereJitter(stale, Now), "evidence above lifetime");
        _boundaries++;
        Compare(true, AiSchedulerAutoEvidenceService.WithinWakeProbeBudget(249.999_999), "wake budget below bound");
        _boundaries++;
        Compare(false, AiSchedulerAutoEvidenceService.WithinWakeProbeBudget(250), "wake budget exact bound");
        double[] sixteen = Enumerable.Range(0, 16).Select(i => (double)i).ToArray();
        _boundaries++;
        CompareDouble(14.25, AiSchedulerAutoEvidenceService.Percentile95Sorted(sixteen), "16-sample interpolated p95");
        return _boundaries;
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (int operation in new[] { -1, 5, 6, int.MaxValue })
        {
            Require(raw_admission(operation, 0, 0, 0, 0, 0, 0, 0) == -1, $"admission operation {operation}");
            count++;
        }
        foreach (int operation in new[] { 0, 2 })
        foreach (byte invalid in new byte[] { 2, 255 })
        {
            Require(raw_admission(operation, invalid, 50, 0, 0, 0, 0, 0) == -1, $"admission a flag op={operation} value={invalid}");
            Require(raw_admission(operation, 1, 50, invalid, 0, 0, 0, 0) == -1, $"admission c flag op={operation} value={invalid}");
            count += 2;
        }
        Require(raw_admission(0, 1, 50, 0, 1, 0, 0, 0) == -1, "eligible unused argument");
        Require(raw_admission(1, 1, 0, 0, 1, 1, Frequency, 0) == -1, "fresh unused flag");
        Require(raw_admission(3, 0, 1, 1, 0, 0, 0, 0) == -1, "budget unused flag");
        Require(raw_admission(4, 0, 1, 1, 0, 0, 0, 16) == -1, "bounded unused flag");
        count += 4;

        foreach (int operation in new[] { -1, 3, int.MaxValue })
        {
            Require(raw_evidence(operation, 1, 1, 1, 1, 1, 1, 1, 20, 16, 1, 0) == -1, $"evidence operation {operation}");
            count++;
        }
        foreach (byte invalid in new byte[] { 3, 255 })
        {
            Require(raw_evidence(0, 1, invalid, 0, 0, 1, 1, 1, 20, 16, 1, 0) == -1, $"captured kind {invalid}");
            Require(raw_evidence(1, 1, 1, 1, invalid, 1, 1, 1, 20, 16, 1, 0) == -1, $"now kind {invalid}");
            Require(raw_evidence(0, 1, 1, 0, 0, 1, 1, 1, 20, 16, invalid, 0) == -1, $"high resolution flag {invalid}");
            Require(raw_evidence(2, 1, 1, 1, 1, 1, 1, 1, 20, 16, 1, invalid) == -1, $"owned flag {invalid}");
            count += 4;
        }
        Require(raw_evidence(0, -1, 0, 0, 0, 1, 1, 1, 20, 16, 1, 0) == -1, "negative captured ticks");
        Require(raw_evidence(1, 1, 1, 3_155_378_975_999_999_999L + 1, 1, 1, 1, 1, 20, 16, 1, 0) == -1, "now ticks above DateTime.MaxValue");
        Require(raw_evidence(0, 1, 1, 1, 1, 1, 1, 1, 20, 16, 1, 0) == -1, "complete unused now");
        Require(raw_evidence(1, 1, 1, 1, 1, 1, 1, 1, 20, 16, 1, 1) == -1, "severe unused owned");
        count += 4;

        Require(raw_percentile(null!, 1, out _) == -1, "percentile null values");
        Require(raw_percentile(new[] { 1.0 }, 65_537, out _) == -1, "percentile size cap");
        Require(raw_percentile(new[] { 1.0 }, uint.MaxValue, out _) == -1, "percentile uint size cap");
        Require(raw_percentile(null!, 0, out double empty) == 1 && double.IsNaN(empty), "percentile empty null input");
        count += 4;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        FieldInfo cache = CacheField();
        RustNativeCore.ProbeVersion = RustNativeCore.AiSchedulerEvidenceAbi - 1;
        cache.SetValue(null, -1);
        Require(!RustNativeCore.TrySchedulerEvidenceEligible(true, 50, false, out _), "old ABI eligible must fall back");
        Require(!RustNativeCore.TrySchedulerEvidenceHasCompleteNativeEvidence(Now, 1, 1, 1, 20, 16, true, out _), "old ABI evidence must fall back");
        Require(!RustNativeCore.TrySchedulerEvidencePercentile95Sorted(new[] { 1.0 }, out _), "old ABI percentile must fall back");
        count += 3;
        RustNativeCore.ProbeVersion = abi;
        cache.SetValue(null, -1);
        RustNativeCore.ProbeAvailable = false;
        Require(!RustNativeCore.TrySchedulerEvidenceShouldProbe(50, false, 0, 1, Frequency, 0, out _), "unavailable core must fall back");
        Require(!RustNativeCore.TrySchedulerEvidenceSevereJitter(Now, Now, 1, 1, 1, 20, 16, true, out _), "unavailable evidence must fall back");
        count += 2;
        RustNativeCore.ProbeAvailable = true;
        cache.SetValue(null, 0);
        Require(!RustNativeCore.TrySchedulerEvidenceFreshQueuedProbe(1, 1, Frequency, out _), "disabled export cache must fall back");
        count++;
        SetFallback(false);
        return count;
    }

    private static int ShortCircuits()
    {
        int count = 0;
        var severe = new AiSchedulerAutoEvidenceService.Evidence(Now, 1, 1, 1, 20, 16, true);
        Compare(false, AiSchedulerAutoEvidenceService.ShouldDeferNewPriorityTrial(true, severe, Now), "owned trial bypasses severe jitter");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.ShouldProbe(50, true, 0, 1, Frequency, 0), "game bypasses cadence");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.ShouldProbe(50, false, 0, 0, Frequency, 0), "invalid current timestamp fails closed");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.ShouldProbe(50, false, 0, 1, 0, 0), "invalid frequency fails closed");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.SevereJitter(severe with { CapturedUtc = Now.AddTicks(1) }, Now), "future evidence fails closed");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.HasCompleteNativeEvidence(severe with { WakeJitterP95Ms = double.NaN }), "NaN p95 is incomplete");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.WithinWakeProbeBudget(double.PositiveInfinity), "infinite budget is invalid");
        count++;
        Compare(false, AiSchedulerAutoEvidenceService.HasCompleteBoundedWakeEvidence(15, 0), "short wake sample is incomplete");
        count++;
        return count;
    }

    private static double[] Loads() => new[]
    {
        double.NaN, double.NegativeInfinity, -1, 0, 24.999_999, 25, 50,
        99.999_999, 100, 100.000_001, double.PositiveInfinity
    };

    private static double[] BudgetCases() => new[]
    {
        double.NaN, double.NegativeInfinity, -1, -0.0, 0, 1, 249.999_999,
        250, 250.000_001, double.PositiveInfinity
    };

    private static double[] P95Cases() => new[]
    {
        double.NaN, double.NegativeInfinity, -1, -0.0, 0, 19.999_999,
        20, 20.000_001, double.PositiveInfinity
    };

    private static IEnumerable<(long Queued, long Started, long Frequency)> FreshCases()
    {
        yield return (0, 0, Frequency);
        yield return (-1, 1, Frequency);
        yield return (1, 0, Frequency);
        yield return (1, 1, Frequency);
        yield return (1, 2, Frequency);
        yield return (1, 1 + Frequency, Frequency);
        yield return (1, 1 + 2 * Frequency, Frequency);
        yield return (1, 1 + 2 * Frequency + 1, Frequency);
        yield return (1, 1, 0);
        yield return (1, 1, -1);
        yield return (1, 2, 1);
        yield return (long.MaxValue - 1, long.MaxValue, Frequency);
    }

    private static IEnumerable<(long Last, long Current, long Frequency)> ProbeCases()
    {
        yield return (0, 1, Frequency);
        yield return (1, 0, Frequency);
        yield return (100, 50, Frequency);
        yield return (100, 100, Frequency);
        yield return (100, 100 + 59 * Frequency, Frequency);
        yield return (100, 100 + 60 * Frequency, Frequency);
        yield return (100, 100 + 899 * Frequency, Frequency);
        yield return (100, 100 + 900 * Frequency, Frequency);
        yield return (100, 100 + 901 * Frequency, Frequency);
        yield return (1, 1, Frequency);
        yield return (1, -1, Frequency);
        yield return (1, 1, 0);
        yield return (1, 1, -1);
    }

    private static DateTime[] CapturedCases() => new[]
    {
        default,
        Now,
        Now.AddTicks(-1),
        Now - TimeSpan.FromMinutes(20),
        (Now - TimeSpan.FromMinutes(20)).AddTicks(-1),
        Now.AddTicks(1),
        DateTime.SpecifyKind(Now.AddSeconds(-1), DateTimeKind.Local),
        DateTime.SpecifyKind(Now.AddSeconds(-1), DateTimeKind.Unspecified),
        DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
    };

    private static IEnumerable<(int Cpu, int Groups, int Efficiencies)> CountCases()
    {
        yield return (1, 1, 1);
        yield return (0, 1, 1);
        yield return (1, 0, 1);
        yield return (1, 1, 0);
        yield return (-1, 1, 1);
        yield return (int.MaxValue, int.MaxValue, int.MaxValue);
    }

    private static IEnumerable<double[]> PercentileCases()
    {
        yield return Array.Empty<double>();
        yield return new[] { 5.0 };
        yield return new[] { double.NaN };
        yield return new[] { double.PositiveInfinity };
        yield return new[] { 0.0, 10.0 };
        yield return new[] { 10.0, 0.0 };
        yield return new[] { 1.0, 2.0, double.NaN };
        yield return new[] { double.NaN, 2.0, 3.0 };
        yield return new[] { -0.0, 0.0 };
        yield return new[] { double.MaxValue, -double.MaxValue };
        yield return new[] { -double.MaxValue, double.MaxValue };
        yield return Enumerable.Range(0, 16).Select(i => (double)i).ToArray();
        yield return Enumerable.Range(0, 17).Select(i => (double)i).ToArray();
        yield return Enumerable.Range(0, 100).Select(i => (double)i).ToArray();
        yield return Enumerable.Range(0, 65_536).Select(i => (double)i).ToArray();
    }

    private static bool ManagedEligible(bool enabled, double load, bool game) =>
        enabled && !game && double.IsFinite(load) && load is >= 25 and <= 100;

    private static bool ManagedFresh(long queued, long started, long frequency) =>
        queued > 0 && started >= queued && frequency > 0 &&
        (double)(started - queued) / frequency <= 2;

    private static bool ManagedProbe(double load, bool game, long last, long current,
        long frequency, int retries)
    {
        if (!ManagedEligible(true, load, game) || current <= 0 || frequency <= 0)
            return false;
        if (last <= 0 || current < last)
            return true;
        double cadence = retries is > 0 and <= 2 ? 60 : 900;
        return (double)(current - last) / frequency >= cadence;
    }

    private static bool ManagedComplete(AiSchedulerAutoEvidenceService.Evidence evidence) =>
        evidence.CapturedUtc != default && evidence.CpuSetCount > 0 &&
        evidence.ProcessorGroups > 0 && evidence.EfficiencyClasses > 0 &&
        evidence.HighResolutionTimerAvailable && evidence.WakeSamples == 16 &&
        double.IsFinite(evidence.WakeJitterP95Ms) && evidence.WakeJitterP95Ms >= 0;

    private static bool ManagedSevere(AiSchedulerAutoEvidenceService.Evidence evidence, DateTime now) =>
        evidence.CapturedUtc != default && now >= evidence.CapturedUtc &&
        now - evidence.CapturedUtc <= TimeSpan.FromMinutes(20) &&
        ManagedComplete(evidence) && evidence.WakeJitterP95Ms >= 20;

    private static bool ManagedDefer(bool owned, AiSchedulerAutoEvidenceService.Evidence evidence, DateTime now) =>
        !owned && ManagedSevere(evidence, now);

    private static bool ManagedBudget(double elapsed) =>
        double.IsFinite(elapsed) && elapsed >= 0 && elapsed < 250;

    private static bool ManagedBounded(int samples, double elapsed) =>
        samples == 16 && ManagedBudget(elapsed);

    private static double ManagedPercentile(IReadOnlyList<double> sorted)
    {
        if (sorted.Count == 0)
            return double.NaN;
        double index = (sorted.Count - 1) * 0.95;
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        double left = sorted[lower];
        double right = sorted[upper];
        if (!double.IsFinite(left) || !double.IsFinite(right) || right < left)
            return double.NaN;
        return left + (right - left) * (index - lower);
    }

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_aiSchedulerEvidenceAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetFallback(bool fallback)
    {
        CacheField().SetValue(null, fallback ? 0 : (RustNativeCore.ProbeVersion >= RustNativeCore.AiSchedulerEvidenceAbi ? 1 : -1));
        RustNativeCore.ProbeAvailable = true;
    }

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Scheduler evidence mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void CompareDouble(double expected, double actual, string label)
    {
        _comparisons++;
        bool equal = double.IsNaN(expected)
            ? double.IsNaN(actual)
            : BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual);
        if (!equal)
            throw new InvalidOperationException($"Scheduler evidence double mismatch at comparison {_comparisons} ({label}): managed=[{expected:R}], native=[{actual:R}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Scheduler evidence raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiSchedulerEvidenceProbe]::Run()
