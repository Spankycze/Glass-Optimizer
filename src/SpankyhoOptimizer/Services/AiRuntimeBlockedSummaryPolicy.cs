using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// A stored "blocked" reason is not a pending optimization. Missing optional
/// Windows components are inventory facts, while real safety vetoes require a
/// different UI category. Do not change any actual admission/rollback rules.
/// </summary>
internal static class AiRuntimeBlockedSummaryPolicy
{
    internal enum Category { None, Unavailable, Unreadable, Protected, Other }

    internal readonly record struct Summary(
        int Protected, int Unavailable, int Other,
        int Observed = 0, int RecentlyUsed = 0, int ObservationCandidates = 0,
        int Unreadable = 0)
    {
        internal int Total => Protected + Unavailable + Other + Unreadable;
        internal int ActiveSafetyVetoes => Protected + Other;
        internal int UnknownObserved => Observed - RecentlyUsed - ObservationCandidates;
    }

    // NativeCore-only classification. Without the core, an unreadable reason
    // stays an active veto and a blocked restore still demands manual review.
    internal static bool RequiresManualRecovery(string? reason) =>
        !RustNativeCore.TryAiRequiresManualRecovery(reason, out bool required) || required;

    internal static Category Classify(string? reason) =>
        RustNativeCore.TryAiBlockedClassify(reason, out int category)
            ? (Category)category
            : Category.Other;

    internal static Summary Count(IReadOnlyList<AiSystemRuntimeItemState> items)
    {
        int count = items.Count;
        var evidence = new RustNativeCore.AiItemEvidence[count];
        for (int i = 0; i < count; i++)
            evidence[i] = RustNativeCore.ToEvidence(items[i]);
        if (RustNativeCore.TryAiBlockedCount(
                evidence, count, out int protectedItems, out int unavailable, out int other,
                out int observed, out int recentlyUsed, out int candidates, out int unreadable))
            return new(protectedItems, unavailable, other, observed, recentlyUsed, candidates, unreadable);
        // Fail closed: without the native core every row counts as a veto.
        return new(count, 0, 0);
    }
}