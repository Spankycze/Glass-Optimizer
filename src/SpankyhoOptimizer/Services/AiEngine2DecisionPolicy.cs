using System;

namespace SpankyhoOptimizer.Services;

// AI Engine 2.0 decision contract: observation is always read-only.
// No browser tuning, networking changes or unsolicited process mutations.
internal enum AiEngine2Phase { AwaitingTelemetry, Observe, EligibleForMeasuredTrial }

internal readonly record struct AiEngine2Decision(
    AiEngine2Phase Phase, string Reason, int Confidence, int NextObservationSeconds);

internal static class AiEngine2DecisionPolicy
{
    // NativeCore-only evaluation; without the native core the engine waits
    // for telemetry instead of deciding from managed re-implementation.
    internal static AiEngine2Decision Evaluate(AiSharedDecisionContext? context, DateTime nowUtc)
    {
        if (!RustNativeCore.TryAiEngine2Evaluate(
                context is not null,
                context?.UpdatedUtc.Ticks ?? 0,
                (byte)(context?.UpdatedUtc.Kind ?? DateTimeKind.Unspecified),
                (int)(context?.Workload ?? AiWorkloadClass.Unknown),
                context?.RealIdle ?? false,
                context?.GameActive ?? false,
                context?.LoadPercent ?? 0,
                context?.SelfPressureScore ?? 0,
                context?.MaintenanceIntervalSeconds ?? 0,
                context?.Confidence ?? 0,
                context?.AllowBackgroundMutation ?? false,
                nowUtc.Ticks, (byte)nowUtc.Kind,
                AiPerformanceExperimentCoordinator.IsActive,
                out int phase, out int confidence, out int interval, out int reason))
            return new(AiEngine2Phase.AwaitingTelemetry, "native decision core unavailable", 0, 60);
        // Code 255 passes through the producer's own context reason.
        string text = reason == 255 ? context!.Reason : RustNativeCore.AiDecisionReasonText(reason);
        return new((AiEngine2Phase)phase, text, confidence, interval);
    }

    // No Windows writes: prove that a high-confidence or forged permission
    // flag cannot bypass foreground, pressure, stale-data or confidence vetoes.
    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        var quiet = new AiSharedDecisionContext(now, AiWorkloadClass.Idle,
            true, false, 12, 0.25, 60, 95, true, "stable");
        if (Evaluate(null, now).Phase != AiEngine2Phase.AwaitingTelemetry ||
            Evaluate(quiet with { UpdatedUtc = now.AddSeconds(-16) }, now).Phase != AiEngine2Phase.AwaitingTelemetry ||
            Evaluate(quiet with { UpdatedUtc = now.AddSeconds(1) }, now).Phase != AiEngine2Phase.AwaitingTelemetry ||
            Evaluate(quiet with { RealIdle = false }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { GameActive = true }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { Workload = AiWorkloadClass.Interactive }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { Workload = AiWorkloadClass.Game }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { LoadPercent = 70 }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { SelfPressureScore = 1.15 }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { Confidence = 71 }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { AllowBackgroundMutation = false }, now).Phase != AiEngine2Phase.Observe ||
            Evaluate(quiet with { LoadPercent = double.NaN }, now).Phase != AiEngine2Phase.AwaitingTelemetry ||
            Evaluate(quiet with { MaintenanceIntervalSeconds = 10 }, now).Phase != AiEngine2Phase.AwaitingTelemetry ||
            (!AiPerformanceExperimentCoordinator.IsActive &&
             Evaluate(quiet, now).Phase != AiEngine2Phase.EligibleForMeasuredTrial))
            throw new InvalidOperationException("AI Engine 2 shared decision safety gates regressed.");
        return "AI_ENGINE2_SHARED_DECISION_SMOKE_OK idle=true foregroundProtected=true " +
               "gameProtected=true pressureProtected=true staleRejected=true confidence=true " +
               "exclusiveTrial=true windowsWrites=0";
    }
}
