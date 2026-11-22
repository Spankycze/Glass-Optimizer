using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Fail-closed admission veto for any optional service which has persisted
/// evidence of real device demand. Never admits a Windows mutation; normal
/// ownership, dependencies, smoothness and measured A/B/A still apply.
/// </summary>
internal static class AiOptionalServiceDemandPolicy
{
    // NativeCore-only; uncertain demand vetoes admission when the core is down.
    internal static bool HasRecentDemand(AiSystemRuntimeItemState state, DateTime nowUtc) =>
        !RustNativeCore.TryAiHasRecentDemand(
            RustNativeCore.ToEvidence(state), nowUtc.Ticks, (byte)nowUtc.Kind, out bool demand) ||
        demand;
}