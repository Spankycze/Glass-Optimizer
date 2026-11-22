namespace SpankyhoOptimizer.Services;

/// <summary>
/// NativeCore-only fan bias advisory. Without the native core no AI bias is
/// granted (0); the base fan curve and the caller's sensor-trust gates still
/// apply, so a missing core never reduces cooling below the base profile.
/// </summary>
public static class AiFanBiasPolicy
{
    public static int Compute(
        double temp,
        double predictedTemp10s,
        double power,
        double load,
        double trend,
        double anomaly,
        string gamePhase,
        double confidence,
        AiWorkloadClass workload) =>
        RustNativeCore.TryAiFanBiasCompute(
            temp, predictedTemp10s, power, load, trend, anomaly,
            gamePhase, confidence, workload, out int bias)
            ? bias
            : 0;
}