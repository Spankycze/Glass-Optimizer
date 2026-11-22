using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Conservative recent-use memory. A momentarily empty printer queue or
/// disconnected Wi-Fi adapter does not erase recently confirmed demand.
/// This policy cannot authorize disabling any Windows component.
/// </summary>
internal static class AiOptionalFeatureRecentUsePolicy
{
    internal static readonly TimeSpan RecentUseWindow = TimeSpan.FromHours(24);

    // NativeCore-only; without the core earlier confirmed demand is preserved.
    internal static DateTime? LastConfirmedUse(
        DateTime? priorUtc, AiOptionalFeatureUsage current, DateTime nowUtc) =>
        RustNativeCore.TryAiLastConfirmedUse(
            priorUtc, (int)current, nowUtc.Ticks, (byte)nowUtc.Kind, out DateTime? use)
            ? use
            : priorUtc;

    internal static AiOptionalFeatureUsage Effective(
        AiOptionalFeatureUsage current, DateTime? lastUsedUtc, DateTime nowUtc) =>
        RustNativeCore.TryAiEffectiveUsage(
            (int)current, lastUsedUtc, nowUtc.Ticks, (byte)nowUtc.Kind, out int usage)
            ? (AiOptionalFeatureUsage)usage
            : lastUsedUtc.HasValue ? AiOptionalFeatureUsage.InUse : current;
}