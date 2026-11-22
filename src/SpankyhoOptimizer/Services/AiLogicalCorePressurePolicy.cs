using System;

namespace SpankyhoOptimizer.Services;

/// <summary>Conservative, passive evidence gate for a busy logical CPU.
/// A single transient spike is never proof of a Windows performance issue.</summary>
internal static class AiLogicalCorePressurePolicy
{
    internal const double MinimumPeakPercent = 92;
    internal const double MaximumOverallPercent = 74.9;
    internal const int RequiredConsecutiveSamples = 3;
    internal static readonly TimeSpan ProviderRetryCooldown = TimeSpan.FromMinutes(5);

    // Counter registration can fail temporarily during Windows startup or a
    // performance-counter rebuild. Retry infrequently, never on every tick.
    // The cooldown/streak decision is NativeCore-only and fails closed (no
    // retry, no streak) when the core is unavailable.
    internal static bool CanRetryProvider(DateTime failedUtc, DateTime nowUtc) =>
        RustNativeCore.TryAiLogicalCoreCanRetryProvider(failedUtc, nowUtc, out bool canRetry) && canRetry;

    internal static int NextStreak(int previous, double? peakPercent, double overallCpuPercent) =>
        RustNativeCore.TryAiLogicalCoreNextStreak(previous, peakPercent, overallCpuPercent, out int streak)
            ? streak
            : 0;

    internal static bool IsSustained(int streak) =>
        RustNativeCore.TryAiLogicalCoreIsSustained(streak, out bool sustained) && sustained;
}
