using System;

namespace SpankyhoOptimizer.Services;

internal static class AiSmoothnessRecoveryPolicy
{
    internal static bool IsSampleGapResetRequired(TimeSpan gap) =>
        RustNativeCore.TryAiSmoothnessSampleGapResetRequired(gap, out bool resetRequired)
            ? resetRequired
            : gap < TimeSpan.Zero || gap > TimeSpan.FromSeconds(75);

    internal static bool RecoveryAllowsExperiment(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown) =>
        RustNativeCore.TryAiSmoothnessRecoveryAllowsExperiment(
                quietSamples, lastPressure, now, cooldown, out bool allowed)
            ? allowed
            : quietSamples >= 3 && now >= lastPressure &&
              (lastPressure == DateTime.MinValue || now - lastPressure >= cooldown);

    internal static int RecoveryRemainingSeconds(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown) =>
        RustNativeCore.TryAiSmoothnessRecoveryRemainingSeconds(
                quietSamples, lastPressure, now, cooldown, out int seconds)
            ? seconds
            : ManagedRecoveryRemainingSeconds(quietSamples, lastPressure, now, cooldown);

    private static int ManagedRecoveryRemainingSeconds(
        int quietSamples, DateTime lastPressure, DateTime now, TimeSpan cooldown)
    {
        if (quietSamples < 3) return 90;
        if (lastPressure == DateTime.MinValue) return 0;
        return Math.Max(0, (int)Math.Ceiling((cooldown - (now - lastPressure)).TotalSeconds));
    }
}
