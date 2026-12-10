using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{

    private AiSmartRuntimeDecision TickPhase(bool enabled, int currentTargetRpm, bool hidOk, string blocker, AiWorkloadClass workload, DateTime nowUtc, RustNativeCore.SmartState state, RustNativeCore.SmartInput input)
    {
        var result = RustNativeCore.SmartTick(ref state, ref input, blocker);
        _previousTemp = state.PreviousPresent != 0 ? state.PreviousTemp : null;
        _previousTempUtc = new DateTime(state.PreviousTicks, (DateTimeKind)state.PreviousKind);
        _smoothedTrend = state.Trend;
        _smoothedAnomaly = state.Anomaly;
        _highAnomalyVotes = state.AnomalyVotes;
        _lastAnomalyEvidenceUtc = new DateTime(state.AnomalyTicks, (DateTimeKind)state.AnomalyKind);
        _lastConfidenceWorkload = (AiWorkloadClass)state.ConfidenceWorkload;
        _workloadStableSamples = state.StableSamples;
        _lastConfidenceSampleUtc = new DateTime(state.ConfidenceTicks, (DateTimeKind)state.ConfidenceKind);

        string gamePhase = RustNativeCore.SmartPhaseText(result.Phase);
        if (!enabled)
        {
            PersistModelIfDue(workload, nowUtc, forceDue: true);
            return new AiSmartRuntimeDecision(
                false, "OFF", gamePhase, 0, 0, result.Predicted,
                "AI Smart Runtime je vypnutý.", BaselineText(workload, nowUtc), _lastAction, 0, false, false);
        }

        if (result.Learn != 0)
        {
            UpdateModel(result.Temp, result.Power, result.Load, input.Rpm, result.Clock, workload, nowUtc);
            _lastModelSampleUtc = nowUtc;
            _lastModelSampleWorkload = workload;
        }

        string prediction = BuildPrediction(result.Temp, result.Predicted, result.Power,
            result.Trend, result.Bias, result.Anomaly, result.Confidence, gamePhase,
            result.TemperatureAvailable != 0);
        MaybeSetAction(result.Anomaly, result.Bias, hidOk, result.TemperatureAvailable != 0,
            input.Rpm, currentTargetRpm, gamePhase, nowUtc);
        PersistModelIfDue(workload, nowUtc);
        return new AiSmartRuntimeDecision(
            true, RustNativeCore.SmartModeText(result.Mode), gamePhase,
            result.RoundedAnomaly, result.RoundedConfidence, result.RoundedPredicted,
            prediction, BaselineText(workload, nowUtc), _lastAction, result.Bias,
            result.Performance != 0, result.Idle != 0);
    }
}
