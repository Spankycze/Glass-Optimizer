using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Slow down optional device probes without delaying live-use detection
/// until the ten-minute historical observation interval. Read-only only.
/// </summary>
internal static class AiOptionalFeatureProbeCadencePolicy
{
    internal static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(2);

    // NativeCore-only; without the core no new probe is scheduled and any
    // observed change still forces a read-only refresh.
    internal static bool Due(DateTime? lastProbeUtc, DateTime nowUtc) =>
        RustNativeCore.TryAiProbeDue(
            lastProbeUtc, nowUtc.Ticks, (byte)nowUtc.Kind, out bool due) && due;

    internal static bool MustRefresh(
        AiOptionalFeatureObservation? previous,
        AiOptionalFeatureObservation next,
        bool deviceProbeDue)
    {
        AiOptionalFeatureObservation prev = previous ?? default;
        bool prevPresent = previous.HasValue;
        return !RustNativeCore.TryAiProbeMustRefresh(
            deviceProbeDue, prevPresent,
            prev.FirstUtc.Ticks, prev.LastUtc.Ticks, prev.Samples, prev.WasRunning,
            next.FirstUtc.Ticks, next.LastUtc.Ticks, next.Samples, next.WasRunning,
            out bool refresh) || refresh;
    }
}