using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// NativeCore-only fan target rate-limit stabilization. Without the native core
/// the clamped request is honored directly (the same value as the non-AI
/// branch), so a missing core never blocks an urgent cooling increase.
/// </summary>
public static class AiFanTargetStabilityPolicy
{
    public static int Stabilize(
        int currentAppliedRpm,
        int requestedRpm,
        double? temperatureC,
        double predictedTemp10s,
        double anomalyScore,
        double confidence,
        AiWorkloadClass workload) =>
        RustNativeCore.TryAiFanTargetStabilize(
            currentAppliedRpm, requestedRpm, temperatureC,
            predictedTemp10s, anomalyScore, confidence, workload, out int stabilized)
            ? stabilized
            : Math.Clamp(requestedRpm, 1620, LianLiSlInfinityService.MaximumRpm);
}