using System;
using System.Runtime.CompilerServices;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{
    public int AdjustAuto65Target(int baseTargetRpm, AiSmartRuntimeDecision decision) =>
        RustNativeCore.SmartAdjustTarget(baseTargetRpm, decision, LianLiSlInfinityService.MaximumRpm);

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
        var text = new DefaultInterpolatedStringHandler(176, 8);
        if (!temperatureAvailable)
        {
            text.AppendLiteral("CPU teplota nedostupná • modelový odhad ");
            text.AppendFormatted(temp, "0.0");
            text.AppendLiteral(" °C → 10 s ");
            text.AppendFormatted(predictedTemp10s, "0.0");
        }
        else
        {
            text.AppendLiteral(direction);
            text.AppendLiteral(" • teď ");
            text.AppendFormatted(temp, "0.0");
            text.AppendLiteral(" °C → 10 s ");
            text.AppendFormatted(predictedTemp10s, "0.0");
        }

        text.AppendLiteral(" °C • ");
        text.AppendFormatted(power, "0");
        text.AppendLiteral(" W • ");
        if (fanBias > 0)
        {
            text.AppendLiteral("předstih +");
            text.AppendFormatted(fanBias);
            text.AppendLiteral(" RPM");
        }
        else if (fanBias < 0)
        {
            text.AppendLiteral("zklidnění ");
            text.AppendFormatted(fanBias);
            text.AppendLiteral(" RPM");
        }
        else
        {
            text.AppendLiteral("bez korekce RPM");
        }

        text.AppendLiteral(" • anomaly ");
        text.AppendFormatted(anomaly, "0");
        text.AppendLiteral(" • confidence ");
        text.AppendFormatted(confidence, "0");
        text.AppendLiteral("%");
        if (gamePhase != "None")
        {
            text.AppendLiteral(" • ");
            text.AppendLiteral(gamePhase);
        }

        return text.ToStringAndClear();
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

    // Ignore only the sample threshold: a stale bootstrap profile must relearn too.
    internal static bool IsWorkloadBaselineFresh(AiSmartWorkloadBaseline baseline, DateTime nowUtc) =>
        IsWorkloadBaselineEligible(Math.Max(baseline.Samples, 20), baseline.UpdatedUtc, nowUtc);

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
