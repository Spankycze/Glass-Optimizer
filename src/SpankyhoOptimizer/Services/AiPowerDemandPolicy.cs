namespace SpankyhoOptimizer.Services;

// NativeCore-only AI power demand core. Without the native library performance
// demand is retained (true) and no AI thermal guard is suggested (false), so an
// invalid or absent core never misclassifies a busy machine as idle.
public static class AiPowerDemandPolicy
{
    public static bool HasPerformanceDemand(
        bool gameActive,
        double loadPercent,
        double? packagePowerW,
        double? clockMHz,
        double anomalyScore,
        AiWorkloadClass workload = AiWorkloadClass.Unknown,
        double confidence = 100) =>
        RustNativeCore.TryAiPowerHasPerformanceDemand(
            gameActive, loadPercent, packagePowerW, clockMHz, anomalyScore, workload, confidence,
            out bool demand)
            ? demand
            : true;

    public static bool ShouldThermalGuard(
        bool gameActive,
        double predictedTemp10s,
        double loadPercent,
        double confidence) =>
        RustNativeCore.TryAiPowerShouldThermalGuard(
            gameActive, predictedTemp10s, loadPercent, confidence, out bool guard) && guard;
}