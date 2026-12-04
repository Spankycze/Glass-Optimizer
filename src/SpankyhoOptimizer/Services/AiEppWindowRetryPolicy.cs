namespace SpankyhoOptimizer.Services;

/// <summary>
/// The bounded EPP A/B/A sampler may repeat a noisy measurement window while
/// holding the SAME original A or candidate B setting. A thermal problem,
/// invalid native sample, or changed Windows plan is never recoverable by
/// "trying until it wins". A workload transition inside one window is
/// recoverable, because the window is discarded, not the trial, and the retry
/// budget (2 per phase, 3 per trial) plus the 360 s trial cap stay in force.
/// The retry decision is NativeCore-only and fails closed (no retry) when the
/// core is unavailable.
/// </summary>
internal static class AiEppWindowRetryPolicy
{

    internal static bool CanRetry(
        string? windowBlocker, int previousPhaseRetries, int previousTrialRetries) =>
        RustNativeCore.TryAiEppWindowCanRetry(
            windowBlocker, previousPhaseRetries, previousTrialRetries, out bool canRetry) && canRetry;
}