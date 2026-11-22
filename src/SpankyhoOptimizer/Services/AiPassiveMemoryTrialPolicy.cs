using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Passive physical-memory evidence attached to a CPU A/B/A experiment.
/// Free physical RAM is not a process allocation or an OS-wide "RAM saved"
/// counter: report it only when candidate and restored-reference snapshots
/// are comparable, distinct, stable and return near the initial baseline.
/// Never use this signal alone to disable a Windows service or task.
/// NativeCore-only: without the core no RAM benefit or regression is confirmed.
/// </summary>
internal static class AiPassiveMemoryTrialPolicy
{
    internal const int RequiredPhaseSamples = AiMaintenanceFeedbackPolicy.RequiredCandidateSamples;
    internal const double MaximumPhaseSpreadMiB = 64;
    internal const double MaximumBaselineDriftMiB = 128;
    internal const double MinimumObservedDifferenceMiB = 128;
    // Do not keep a CPU-only "win" if the identical A/B/A experiment
    // reliably demonstrates a substantial physical RAM regression.
    internal const double MinimumConfirmedRegressionMiB = 256;
    // An imported "RAM benefit" larger than the service's own admissible
    // physical-memory range is corrupt. This is not a machine-wide saving.
    internal const double MaximumHistoricalAvailableRamBenefitMiB = 16777216;

    internal static bool CredibleHistoricalAvailableRamBenefit(double? value) =>
        RustNativeCore.TryAiCredibleRamBenefit(value, out bool credible) && credible;

    internal readonly record struct Evidence(bool Confirmed, double BenefitMiB, string Reason);
    internal readonly record struct Regression(bool Confirmed, double LostMiB, string Reason);

    internal static double? FreshAvailableMiB(
        AiSystemSmoothnessHealth? snapshot, DateTime nowUtc,
        DateTime? previousSampleUtc, DateTime? phaseStartedUtc)
    {
        if (snapshot is not AiSystemSmoothnessHealth health)
            return null;
        return RustNativeCore.TryAiFreshAvailableMiB(
            true, health.UpdatedUtc.Ticks, (byte)health.UpdatedUtc.Kind,
            health.CpuLoadPercent, health.UsedRamPercent, health.FreeRamGiB,
            health.State, health.GameActive,
            health.DiskBusyPercent.HasValue, health.DiskBusyPercent ?? 0,
            health.DiskLatencyMs.HasValue, health.DiskLatencyMs ?? 0,
            health.LogicalCorePressureSamples,
            health.HottestLogicalProcessorPercent.HasValue, health.HottestLogicalProcessorPercent ?? 0,
            previousSampleUtc, phaseStartedUtc,
            nowUtc.Ticks, (byte)nowUtc.Kind, out double? mib)
            ? mib
            : null;
    }

    internal static Evidence Evaluate(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB,
        double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB,
        double? referenceMinMiB, double? referenceMaxMiB)
    {
        if (RustNativeCore.TryAiPassiveRamEvaluate(
                baselineMiB, candidateCount, candidateTotalMiB, candidateMinMiB, candidateMaxMiB,
                referenceCount, referenceTotalMiB, referenceMinMiB, referenceMaxMiB,
                out bool confirmed, out double benefit, out int reason))
            return new(confirmed, benefit, RustNativeCore.AiRamEvaluateReasonText(reason));
        return new(false, 0, RustNativeCore.AiRamEvaluateReasonText(0));
    }

    internal static Regression EvaluateRegression(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB,
        double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB,
        double? referenceMinMiB, double? referenceMaxMiB)
    {
        if (RustNativeCore.TryAiPassiveRamRegression(
                baselineMiB, candidateCount, candidateTotalMiB, candidateMinMiB, candidateMaxMiB,
                referenceCount, referenceTotalMiB, referenceMinMiB, referenceMaxMiB,
                out bool confirmed, out double lost, out int reason))
            return new(confirmed, lost, RustNativeCore.AiRamRegressionReasonText(reason));
        return new(false, 0, RustNativeCore.AiRamRegressionReasonText(0));
    }

    internal static bool OutweighsVerifiedCpuGain(
        AiMaintenanceFeedbackVerdict cpuVerdict, Regression memoryRegression) =>
        RustNativeCore.TryAiRamOutweighsCpu(
            cpuVerdict.Ready, cpuVerdict.Accepted, memoryRegression.Confirmed, out bool outweighs) &&
        outweighs;

    internal static bool SampleMeanConsistent(
        double mean, int count, double minimum, double maximum) =>
        RustNativeCore.TryAiSampleMeanConsistent(mean, count, minimum, maximum, out bool consistent) &&
        consistent;

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var snapshot = new AiSystemSmoothnessHealth(
            now.AddSeconds(-12), 2, 45, 8, "Normal", "", false);
        Evidence good = Evaluate(
            8192, 3, 3 * 8400, 8384, 8416,
            3, 3 * 8180, 8164, 8196);
        if (!good.Confirmed || good.BenefitMiB != 220 ||
            FreshAvailableMiB(snapshot, now, null, now.AddSeconds(-20)) != 8192 ||
            FreshAvailableMiB(snapshot, now, now.AddSeconds(-12), null) != null ||
            FreshAvailableMiB(snapshot, now, null, now.AddSeconds(-10)) != null ||
            FreshAvailableMiB(snapshot with { State = "Memory pressure" }, now, null, null) != null ||
            FreshAvailableMiB(snapshot with { GameActive = true }, now, null, null) != null ||
            FreshAvailableMiB(snapshot with { UpdatedUtc = now.AddMinutes(-2) }, now, null, null) != null ||
            FreshAvailableMiB(snapshot with { FreeRamGiB = double.NaN }, now, null, null) != null ||
            Evaluate(8192, 2, 2 * 8400, 8384, 8416, 3, 3 * 8180, 8164, 8196).Confirmed ||
            Evaluate(8192, 3, 3 * 8400, 8384, 8416, 2, 2 * 8180, 8164, 8196).Confirmed ||
            Evaluate(8192, 3, 3 * 8400, 8200, 8600, 3, 3 * 8180, 8164, 8196).Confirmed ||
            Evaluate(8192, 3, 3 * 8400, 8384, 8416, 3, 3 * 7800, 7784, 7816).Confirmed ||
            Evaluate(8192, 3, 3 * 8240, 8224, 8256, 3, 3 * 8180, 8164, 8196).Confirmed ||
            Evaluate(double.NaN, 3, 3 * 8400, 8384, 8416, 3, 3 * 8180, 8164, 8196).Confirmed)
            throw new InvalidOperationException(
                "Passive RAM evidence accepted missing, stale, noisy or non-restored A/B/A.");
        return "AI_PASSIVE_RAM_ABA_SMOKE_OK candidate3=true restored3=true " +
               "duplicateSnapshotsRejected=true driftRejected=true noiseRejected=true " +
               "cpuVerdictIndependent=true noAdditionalSampler=true writes=0";
    }
}