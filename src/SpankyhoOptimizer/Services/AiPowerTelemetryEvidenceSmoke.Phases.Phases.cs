using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiPowerTelemetryEvidenceSmoke
{

    private static (AiSystemPerformanceSample[] A, AiSystemPerformanceSample[] B, AiSystemPerformanceSample[] A2) CheckSkippedBusyGapCasesPhase()
    {
        DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var gapWindow = Window(start, 0, 10, 50, 2);
        // Skipped/busy samples must never conceal an excessive time gap.
        gapWindow[3] = gapWindow[3] with { Utc = gapWindow[3].Utc.AddSeconds(46) };
        for (int i = 4; i < gapWindow.Length; i++)
            gapWindow[i] = gapWindow[i] with { Utc = gapWindow[i].Utc.AddSeconds(46) };
        CheckTelemetryEvidence(AiSystemPerformancePolicy.WindowBlocker(gapWindow) ==
            "Duplicate/out-of-order/gapped measurements",
            "skipped native reads cannot create a comparable A/B/A window across a long gap");
        var a = Window(start, 0, 10, 50, 2);
        var b = Window(start, 60, 8, 50, 2);
        var a2 = Window(start, 120, 10, 50, 2);
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, a2).Accepted,
            "stable A/B/A measurable gain accepted");
        var noisyCandidate = Window(start, 60, 8.25, 50, 2);
        for (int i = 3; i < noisyCandidate.Length; i++)
            noisyCandidate[i] = noisyCandidate[i] with { FixedWorkMs = 9.35 };
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, noisyCandidate, a2).Accepted,
            "candidate dispersion prevents false measured gain");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 56, 2), a2).Accepted,
            "candidate thermal drift rejected");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 4)).Accepted,
            "recovered scheduler drift rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 55, 2), a2).Accepted,
            "candidate thermal boundary plus five accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 44, 2), a2).Accepted,
            "candidate thermal drop of six rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 53, 2)).Accepted,
            "reference temperature boundary plus three accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 54, 2)).Accepted,
            "reference temperature plus four rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 3)).Accepted,
            "reference scheduler boundary plus one accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 0.5)).Accepted,
            "reference scheduler decrease beyond one rejected");

        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveReason(
            "Temperature changed between A/B/A windows; inconclusive"),
            "thermal comparison is inconclusive, not candidate rejection");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveReason(
            "Reference scheduler-delay changed; inconclusive"),
            "reference scheduler shift is inconclusive, not candidate rejection");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.HasInconclusiveEvidence(
            "Trial inconclusive: Reference scheduler-delay changed; inconclusive"),
            "persisted reference scheduler shift uses inconclusive cooldown");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsInconclusiveReason("Scheduler-delay regression"),
            "candidate scheduler regression remains rejection");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsInconclusiveReason(
            "No significant repeatable fixed-work improvement"),
            "inadequate measured gain remains rejection");
        DateTime verdictAt = start.AddHours(1);
        const string thermalEvidence = "Trial inconclusive: Temperature changed between A/B/A windows; inconclusive";
        const string schedulerEvidence = "Trial inconclusive: Reference scheduler-delay changed; inconclusive";
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(thermalEvidence) == TimeSpan.FromMinutes(20),
            "temperature drift uses twenty-minute retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(schedulerEvidence) == TimeSpan.FromMinutes(20),
            "scheduler drift uses twenty-minute retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsRetryCooldownActive(verdictAt, thermalEvidence, verdictAt.AddMinutes(19)),
            "temperature retry blocked before cooldown expires");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsRetryCooldownActive(verdictAt, thermalEvidence, verdictAt.AddMinutes(20)),
            "temperature retry allowed at cooldown boundary");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence("Scheduler-delay regression") == TimeSpan.FromHours(24),
            "real scheduler regression keeps twenty-four-hour cooldown");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.HasInconclusiveEvidence(
            "Trial inconclusive: Scheduler-delay regression"),
            "forged inconclusive prefix cannot shorten candidate regression cooldown");
        return (a, b, a2);
    }
}

