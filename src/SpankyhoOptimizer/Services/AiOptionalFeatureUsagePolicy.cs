namespace SpankyhoOptimizer.Services;

// Presence is not usage. A disconnected adapter or an installed spooler is
// evidence for observation, never by itself permission to disable a feature.
public enum AiOptionalFeatureUsage { Unknown, InUse, CandidateForObservation }

internal static class AiOptionalFeatureUsagePolicy
{
    // NativeCore-only; fail closed toward Unknown when the core is unavailable.
    internal static AiOptionalFeatureUsage Classify(
        bool installed, bool usageSignalKnown, bool currentlyInUse,
        bool hasPendingWork, bool backgroundDependencyPresent) =>
        RustNativeCore.TryAiFeatureUsageClassify(
            installed, usageSignalKnown, currentlyInUse,
            hasPendingWork, backgroundDependencyPresent, out int usage)
            ? (AiOptionalFeatureUsage)usage
            : AiOptionalFeatureUsage.Unknown;
}