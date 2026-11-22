using System;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{
    public int AdjustAuto65Target(int baseTargetRpm, AiSmartRuntimeDecision decision) =>
        RustNativeCore.SmartAdjustTarget(baseTargetRpm, decision, LianLiSlInfinityService.MaximumRpm);

    private static string DetectGamePhase(bool gameActive, double load, double power, double clock) =>
        RustNativeCore.SmartGamePhase(gameActive, load, power, clock);

    private double CalculateAnomaly(
        double temp,
        double power,
        double load,
        double avgRpm,
        int targetRpm,
        bool hidOk,
        string blocker,
        AiSmartWorkloadBaseline baseline,
        bool temperatureAvailable,
        bool powerAvailable,
        bool loadAvailable) =>
        RustNativeCore.SmartAnomaly(temp, power, load, avgRpm, targetRpm, hidOk,
            blocker, baseline, temperatureAvailable, powerAvailable, loadAvailable);

    private double CalculateConfidence(
        bool hidOk,
        bool temperatureAvailable,
        bool powerAvailable,
        AiSmartWorkloadBaseline baseline,
        DateTime nowUtc) =>
        RustNativeCore.SmartConfidence(hidOk, temperatureAvailable, powerAvailable, baseline, nowUtc);

    internal static double AdjustConfidenceForTelemetry(
        double sampleConfidence,
        bool hidOk,
        bool temperatureAvailable,
        bool powerAvailable,
        bool modelFresh) =>
        RustNativeCore.SmartConfidenceTelemetry(sampleConfidence, hidOk, temperatureAvailable, powerAvailable, modelFresh);

    internal static double AdjustConfidenceForWorkloadStability(
        double confidence,
        AiWorkloadClass workload,
        int stableSamples) =>
        RustNativeCore.SmartConfidenceStability(confidence, workload, stableSamples);

    internal static double NormalizeTemperatureTrend(double deltaCelsius, double elapsedSeconds) =>
        RustNativeCore.SmartTrend(deltaCelsius, elapsedSeconds);

    private double PredictTemperature10s(
        double temp,
        double power,
        double load,
        double trend,
        AiSmartWorkloadBaseline baseline) =>
        RustNativeCore.SmartPredict(temp, power, load, trend, baseline);

    private static string BuildPrediction(
        double temp,
        double predictedTemp10s,
        double power,
        double trend,
        int fanBias,
        double anomaly,
        double confidence,
        string gamePhase,
        bool temperatureAvailable)
    {
        string direction = RustNativeCore.SmartDirection(trend);
        string fan = fanBias > 0
            ? $"předstih +{fanBias} RPM"
            : fanBias < 0
                ? $"zklidnění {fanBias} RPM"
                : "bez korekce RPM";

        string game = gamePhase == "None" ? string.Empty : $" • {gamePhase}";
        if (!temperatureAvailable)
        {
            return $"CPU teplota nedostupná • modelový odhad {temp:0.0} °C → 10 s {predictedTemp10s:0.0} °C • {power:0} W • {fan} • anomaly {anomaly:0} • confidence {confidence:0}%{game}";
        }

        return $"{direction} • teď {temp:0.0} °C → 10 s {predictedTemp10s:0.0} °C • {power:0} W • {fan} • anomaly {anomaly:0} • confidence {confidence:0}%{game}";
    }

    private void MaybeSetAction(
        double anomaly,
        int fanBias,
        bool hidOk,
        bool temperatureAvailable,
        double avgRpm,
        int targetRpm,
        string gamePhase,
        DateTime now)
    {
        string? action = RustNativeCore.SmartAction(anomaly, fanBias, hidOk, temperatureAvailable,
            avgRpm, targetRpm, gamePhase, _lastAction, _lastActionUtc, now);
        if (action != null)
            SetAction(action, now, anomaly, fanBias);
    }

    private void SetAction(
        string action,
        DateTime now,
        double anomaly,
        int fanBias)
    {
        _lastAction = action;
        _lastActionUtc = now;
        if (RustNativeCore.SmartLogDue(action, _lastLoggedAction, _lastActionLogUtc, now))
        {
            _lastLoggedAction = action;
            _lastActionLogUtc = now;
            LogService.Info("hardware", $"AI_SMART action={action} anomaly={anomaly:0.0} bias={fanBias}");
        }
    }

    internal static bool IsWorkloadBaselineEligible(
        int samples,
        DateTime updatedUtc,
        DateTime nowUtc) =>
        RustNativeCore.SmartBaselineEligible(samples, updatedUtc, nowUtc);

    // Canonical immutable keys avoid enum formatting and repeated allocations
    // in the learning path while preserving the exact persisted JSON keys.
    internal static string WorkloadKey(AiWorkloadClass workload) => workload switch
    {
        AiWorkloadClass.Idle => "Idle",
        AiWorkloadClass.Background => "Background",
        AiWorkloadClass.Interactive => "Interactive",
        AiWorkloadClass.Game => "Game",
        _ => "Unknown"
    };

    private AiSmartWorkloadBaseline ResolveBaseline(AiWorkloadClass workload, DateTime nowUtc) =>
        ResolveBaseline(workload, nowUtc, out _);

    private AiSmartWorkloadBaseline ResolveBaseline(AiWorkloadClass workload, DateTime nowUtc, out bool specialized)
    {
        specialized = false;
        if (workload != AiWorkloadClass.Unknown &&
            _model.Workloads != null &&
            _model.Workloads.TryGetValue(WorkloadKey(workload), out AiSmartWorkloadBaseline? learned) &&
            IsWorkloadBaselineEligible(learned.Samples, learned.UpdatedUtc, nowUtc))
        {
            specialized = true;
            return learned;
        }

        if (ReferenceEquals(_globalBaselineSourceModel, _model) && _globalBaselineCache != null)
            return _globalBaselineCache;

        _globalBaselineSourceModel = _model;
        _globalBaselineCache = new AiSmartWorkloadBaseline(
            _model.Samples,
            _model.AvgTempC,
            _model.AvgPowerW,
            _model.AvgLoadPercent,
            _model.AvgRpm,
            _model.AvgClockMHz,
            _model.UpdatedUtc);
        return _globalBaselineCache;
    }

    internal static AiSmartWorkloadBaseline LearnWorkloadBaseline(
        AiSmartWorkloadBaseline? current,
        double temp,
        double power,
        double load,
        double rpm,
        double clock,
        DateTime now) =>
        RustNativeCore.SmartLearn(current, temp, power, load, rpm, clock, now);
}
