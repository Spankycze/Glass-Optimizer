using System;

namespace SpankyhoOptimizer.Services;

/// <summary>Conservative, passive evidence gate for a busy logical CPU.
/// A single transient spike is never proof of a Windows performance issue.</summary>
internal static class AiLogicalCorePressurePolicy
{

    // Counter registration can fail temporarily during Windows startup or a
    // performance-counter rebuild. Retry infrequently, never on every tick.
    // The cooldown/streak decision is NativeCore-only and fails closed (no
    // retry, no streak) when the core is unavailable.

    internal static int NextStreak(int previous, double? peakPercent, double overallCpuPercent) =>
        RustNativeCore.TryAiLogicalCoreNextStreak(previous, peakPercent, overallCpuPercent, out int streak)
            ? streak
            : 0;

    internal static bool IsSustained(int streak) =>
        RustNativeCore.TryAiLogicalCoreIsSustained(streak, out bool sustained) && sustained;
}
