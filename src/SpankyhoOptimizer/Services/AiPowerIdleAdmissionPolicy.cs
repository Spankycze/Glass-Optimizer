namespace SpankyhoOptimizer.Services;

/// <summary>
/// Admit an AI-suggested idle power vote only with low, trustworthy load.
/// The OS's independent real-idle signal remains separate. No plan is written here.
/// NativeCore-only: without the native core no suggested idle vote is admitted.
/// </summary>
internal static class AiPowerIdleAdmissionPolicy
{
    internal static bool AllowsSuggestedIdle(
        bool preferIdle,
        AiWorkloadClass workload,
        double confidence,
        double anomalyScore,
        double loadPercent,
        double? packagePowerW) =>
        RustNativeCore.TryAiPowerIdleAllowsSuggested(
            preferIdle, workload, confidence, anomalyScore, loadPercent, packagePowerW,
            out bool allowed) && allowed;
}