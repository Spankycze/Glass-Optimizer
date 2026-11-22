namespace SpankyhoOptimizer.Services;

// NativeCore-only AI power transition vote core. Without the native library the
// fallback interactive gain stays minimal (1) and no AI performance vote gain is
// added (0); ordinary load-based Performance and thermal guards still apply.
public static class AiPowerTransitionPolicy
{
    // With AI Smart disabled, ordinary load-based Performance still responds
    // promptly to a clearly identified heavy foreground workload. Thermal
    // guards are evaluated before this policy in ChooseMode.
    public static int FallbackInteractiveVoteGain(
        AiWorkloadClass workload, double cpuLoadPercent) =>
        RustNativeCore.TryAiPowerFallbackInteractiveVoteGain(workload, cpuLoadPercent, out int gain)
            ? gain
            : 1;

    public static int PerformanceVoteGain(
        bool performanceSignal,
        AiWorkloadClass workload,
        double confidence,
        double loadPercent,
        double? packagePowerW) =>
        RustNativeCore.TryAiPowerPerformanceVoteGain(
            performanceSignal, workload, confidence, loadPercent, packagePowerW, out int gain)
            ? gain
            : 0;
}