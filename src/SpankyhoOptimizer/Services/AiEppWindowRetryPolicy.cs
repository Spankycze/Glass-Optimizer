namespace SpankyhoOptimizer.Services;

/// <summary>
/// The bounded EPP A/B/A sampler may repeat a noisy measurement window while
/// holding the SAME original A or candidate B setting. A workload transition,
/// thermal problem, invalid native sample, or changed Windows plan is never
/// recoverable by "trying until it wins". The retry decision is NativeCore-only
/// and fails closed (no retry) when the core is unavailable.
/// </summary>
internal static class AiEppWindowRetryPolicy
{
    internal const int MaxRetriesPerPhase = 2;
    internal const int MaxRetriesPerTrial = 3;

    internal static bool CanRetry(
        string? windowBlocker, int previousPhaseRetries, int previousTrialRetries) =>
        RustNativeCore.TryAiEppWindowCanRetry(
            windowBlocker, previousPhaseRetries, previousTrialRetries, out bool canRetry) && canRetry;
}