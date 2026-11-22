using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

public sealed record AiSmartRuntimeDecision(
    bool Enabled,
    string Mode,
    string GamePhase,
    double AnomalyScore,
    double Confidence,
    double PredictedTemp10s,
    string Prediction,
    string LearnedBaseline,
    string LastAction,
    int FanRpmBias,
    bool PreferPerformance,
    bool PreferIdle);

internal sealed record AiSmartWorkloadBaseline(
    int Samples,
    double AvgTempC,
    double AvgPowerW,
    double AvgLoadPercent,
    double AvgRpm,
    double AvgClockMHz,
    DateTime UpdatedUtc);

internal sealed record AiSmartRuntimeModel(
    int Samples,
    double AvgTempC,
    double AvgPowerW,
    double AvgLoadPercent,
    double AvgRpm,
    double AvgClockMHz,
    DateTime UpdatedUtc,
    Dictionary<string, AiSmartWorkloadBaseline>? Workloads = null);

public sealed partial class AiSmartRuntimeService
{
    private AiSmartRuntimeModel _model = LoadModel();
    private DateTime _lastPersistUtc = DateTime.MinValue;
    private DateTime _lastPersistFailureUtc = DateTime.MinValue;
    private DateTime _lastModelSampleUtc = DateTime.MinValue;
    private AiWorkloadClass _lastModelSampleWorkload = AiWorkloadClass.Unknown;
    private bool _modelDirty;
    private DateTime _lastActionUtc = DateTime.MinValue;
    private DateTime _lastActionLogUtc = DateTime.MinValue;
    private string _lastAction = "none";
    private string _lastLoggedAction = string.Empty;
    // Keep the original private fields: existing reflection smokes seed/read
    // them. The inline ABI snapshot is only a transport, not another owner.
    private double? _previousTemp;
    private DateTime _previousTempUtc = DateTime.MinValue;
    private double _smoothedTrend;
    private double _smoothedAnomaly;
    private int _highAnomalyVotes;
    private DateTime _lastAnomalyEvidenceUtc = DateTime.MinValue;
    private AiWorkloadClass _lastConfidenceWorkload = AiWorkloadClass.Unknown;
    private int _workloadStableSamples;
    private DateTime _lastConfidenceSampleUtc = DateTime.MinValue;
    // Baseline labels are shown every tick, while learned baselines change infrequently.
    private AiSmartWorkloadBaseline? _lastBaselineLabelValue;
    private string? _lastBaselineLabelSource;
    private string? _lastBaselineLabelText;
    private AiSmartRuntimeModel? _globalBaselineSourceModel;
    private AiSmartWorkloadBaseline? _globalBaselineCache;

    public AiSmartRuntimeDecision Tick(
        bool enabled,
        CpuTemperatureService.CpuTelemetrySample telemetry,
        int[]? fanRpms,
        int currentTargetRpm,
        bool hidOk,
        bool gameActive,
        bool realIdle,
        double loadPercent,
        string blocker,
        AiWorkloadClass workload = AiWorkloadClass.Unknown)
    {
        DateTime nowUtc = DateTime.UtcNow;
        var state = new RustNativeCore.SmartState
        {
            PreviousTemp = _previousTemp.GetValueOrDefault(),
            PreviousPresent = _previousTemp.HasValue ? 1 : 0,
            PreviousTicks = _previousTempUtc.Ticks,
            PreviousKind = (int)_previousTempUtc.Kind,
            Trend = _smoothedTrend,
            Anomaly = _smoothedAnomaly,
            AnomalyVotes = _highAnomalyVotes,
            AnomalyTicks = _lastAnomalyEvidenceUtc.Ticks,
            AnomalyKind = (int)_lastAnomalyEvidenceUtc.Kind,
            ConfidenceWorkload = (int)_lastConfidenceWorkload,
            StableSamples = _workloadStableSamples,
            ConfidenceTicks = _lastConfidenceSampleUtc.Ticks,
            ConfidenceKind = (int)_lastConfidenceSampleUtc.Kind
        };
        var input = new RustNativeCore.SmartInput
        {
            Baseline = enabled ? RustNativeCore.SmartBaselineOf(ResolveBaseline(workload, nowUtc)) : default,
            Now = nowUtc.Ticks,
            LastModelTicks = _lastModelSampleUtc.Ticks,
            LastModelWorkload = (int)_lastModelSampleWorkload,
            Temp = telemetry.Celsius ?? double.NaN,
            Power = telemetry.PackagePowerW ?? double.NaN,
            Clock = telemetry.EffectiveClockMHz ?? double.NaN,
            Load = loadPercent,
            Rpm = enabled ? AverageActiveRpm(fanRpms) : 0,
            Target = currentTargetRpm,
            Workload = (int)workload,
            Enabled = enabled ? 1 : 0,
            Hid = hidOk ? 1 : 0,
            Game = gameActive ? 1 : 0,
            Idle = realIdle ? 1 : 0
        };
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
