using System;

namespace SpankyhoOptimizer.Services;

public sealed record AiMaintenanceFeedbackVerdict(
    bool Ready,
    bool Accepted,
    string Reason,
    double ImprovementPercent,
    double ImprovementAbsolute);

public static class AiMaintenanceFeedbackPolicy
{
    public const int RequiredCandidateSamples = 3;
    public const double MinimumImprovementPercent = 10.0;
    public const double MinimumAbsoluteImprovement = 0.15;
    public const double MinimumSpreadTolerance = 0.25;
    public const double MaximumRelativeSpread = 0.45;
    public static readonly TimeSpan MaximumVerificationDuration = TimeSpan.FromMinutes(30);

    public static AiMaintenanceFeedbackVerdict Evaluate(
        double baselineLoadPercent,
        int candidateSamples,
        double candidateLoadTotal,
        double? candidateMin = null,
        double? candidateMax = null) =>
        RustNativeCore.MaintenanceFeedback(false, baselineLoadPercent, 0, candidateSamples,
            candidateLoadTotal, candidateMin, candidateMax);

    public static AiMaintenanceFeedbackVerdict EvaluateAba(
        double baselineLoadPercent,
        double candidateLoadPercent,
        int referenceSamples,
        double referenceLoadTotal,
        double? candidateMin = null,
        double? candidateMax = null,
        double? referenceMin = null,
        double? referenceMax = null) =>
        RustNativeCore.MaintenanceFeedback(true, baselineLoadPercent, candidateLoadPercent, referenceSamples,
            referenceLoadTotal, candidateMin, candidateMax, referenceMin, referenceMax);

    internal static string RunFunctionalGuardSmoke()
    {
        AiMaintenanceFeedbackVerdict candidate = Evaluate(1.5, 3, 3.6, 1.1, 1.3);
        AiMaintenanceFeedbackVerdict aba = EvaluateAba(
            1.5, 1.1, 3, 4.5, 1.0, 1.2, 1.4, 1.6);
        // Exercise the median attribution gate in the release smoke too:
        // a single favorable low outlier can make the average appear faster
        // even though the middle CPU sample did not improve repeatably.
        AiMaintenanceFeedbackVerdict falseMeanWin = EvaluateAba(
            1.5, 1.30, 3, 4.5, 1.00, 1.50, 1.4, 1.6);
        AiMaintenanceFeedbackVerdict trueMedianWin = EvaluateAba(
            1.5, 1.10, 3, 4.5, 1.00, 1.25, 1.4, 1.6);
        if (!candidate.Ready || !candidate.Accepted ||
            !aba.Ready || !aba.Accepted ||
            !falseMeanWin.Ready || falseMeanWin.Accepted ||
            !trueMedianWin.Ready || !trueMedianWin.Accepted ||
            Evaluate(1.5, 3, 3.6).Accepted ||
            !Evaluate(1.5, 3, 3.6).Ready ||
            !Evaluate(double.NaN, 3, 3.6, 1.1, 1.3).Ready ||
            Evaluate(double.NaN, 3, 3.6, 1.1, 1.3).Accepted ||
            Evaluate(1.5, 3, 3.6, 0.1, 2.0).Accepted ||
            EvaluateAba(1.5, 1.1, 3, 4.5, 1.0, 1.2).Accepted ||
            !EvaluateAba(double.NaN, 1.1, 3, 4.5, 1.0, 1.2, 1.4, 1.6).Ready ||
            EvaluateAba(1.5, 1.1, 3, 9.0, 1.0, 1.2, 2.9, 3.1).Accepted)
            throw new InvalidOperationException(
                "AI maintenance feedback accepted incomplete/invalid evidence or rejected valid A/B/A.");

        return "AI_ABA_EVIDENCE_GUARD_SMOKE_OK stableCandidate=true " +
            "abaConfirmed=true missingRangeRejected=true invalidDataClosesTrial=true " +
            "referenceDriftRejected=true readOnly=true writes=0";
    }
}
