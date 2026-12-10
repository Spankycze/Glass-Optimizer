using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Pure production-policy checks. No powercfg, service, registry or fan writes.
internal static partial class AiPowerTelemetryEvidenceSmoke
{
    internal static async Task RunAsync()
    {
        CheckPowerUsabilityCases();
        CheckClockMetadataCases();
        CheckConfidenceAndAnomalyCases();
        CheckThermalPlausibilityCases();
        CheckMeasuredPowerDemandCases();
        CheckCpuFallbackDemandCases();
        CheckTrialVoteGainCases();
        CheckPowerPolicyBoundaries();
        CheckKnownGameAdmissionCases();
        CheckThermalGuardCases();
        CheckAbaComparabilityCases();
        (var gapA, var gapB, var gapA2) = CheckSkippedBusyGapCases();
        DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ExerciseVerdictClassificationCooldownPath(gapA, gapB, gapA2, start);
        var coldProbe = await VerifyNativeProbeConcurrencyAsync();
        var probe = await VerifyNativeCpuSamplingIntervalAsync(coldProbe);
        await VerifyCancellationBacklogSlotAsync();
        await VerifySerializationGateStallAsync();
        await MeasureCallerLatencyDeltas(probe);

        return;
    }
}


