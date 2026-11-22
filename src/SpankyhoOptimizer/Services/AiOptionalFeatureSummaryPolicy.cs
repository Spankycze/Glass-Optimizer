namespace SpankyhoOptimizer.Services;

/// <summary>
/// Read-only device and per-user observation rows are inventory, not blocked
/// mutation attempts. Preserve all genuine rollback and safety blocks.
/// </summary>
internal static class AiOptionalFeatureSummaryPolicy
{
    // NativeCore-only; without the core no row is hidden as passive inventory
    // and every non-empty reason keeps its conservative veto.
    internal static bool IsPassiveObservation(AiSystemRuntimeItemState item) =>
        RustNativeCore.TryAiIsPassiveObservation(RustNativeCore.ToEvidence(item), out bool passive) &&
        passive;

    internal static bool CountsAsBlocked(AiSystemRuntimeItemState item) =>
        !RustNativeCore.TryAiCountsAsBlocked(RustNativeCore.ToEvidence(item), out bool blocked) ||
        blocked;
}