using System;

namespace SpankyhoOptimizer.Services;

internal readonly record struct NicAbEvaluation(
    double BaselineScore, double TrialScore, double RequiredGain, bool Improved);

internal static class NicAbEvaluationPolicy
{
    internal static NicAbEvaluation Evaluate(NetworkLatencyReport baseline, NetworkLatencyReport trial) =>
        RustNativeCore.TryEvaluateNicAb(
            baseline.AvgMs, baseline.JitterMs, baseline.LossPercent,
            trial.AvgMs, trial.JitterMs, trial.LossPercent,
            out double baselineScore, out double trialScore, out double requiredGain,
            out bool improved)
            ? new NicAbEvaluation(baselineScore, trialScore, requiredGain, improved)
            : ManagedEvaluate(baseline, trial);

    internal static NicAbEvaluation ManagedEvaluate(NetworkLatencyReport baseline, NetworkLatencyReport trial)
    {
        double baselineScore = Score(baseline);
        double trialScore = Score(trial);
        double requiredGain = Math.Max(0.5, baselineScore * 0.03);
        bool improved =
            trial.LossPercent <= baseline.LossPercent &&
            trialScore + requiredGain < baselineScore;
        return new NicAbEvaluation(baselineScore, trialScore, requiredGain, improved);
    }

    private static double Score(NetworkLatencyReport report) =>
        report.AvgMs + (report.JitterMs * 1.5) + (report.LossPercent * 10.0);
}
