using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Autonomous optimization candidate exploration and measured-outcome learning.
/// Only changes selection cadence, never relaxes a mutation's safety checks.
/// NativeCore-only: without the core, rotation stays at the first candidate,
/// cooldowns stay maximal and no benefit evidence survives a restore.
/// </summary>
internal static partial class AiMaintenanceCandidatePolicy
{
    internal static int NextCursor(int cursor, int count) =>
        RustNativeCore.TryAiNextCursor(cursor, count, out int next) ? next : 0;

    internal static int IndexAt(int cursor, int offset, int count) =>
        RustNativeCore.TryAiIndexAt(cursor, offset, count, out int index) ? index : 0;

    internal static bool IsMeasuredNoBenefit(AiMaintenanceFeedbackVerdict verdict) =>
        RustNativeCore.TryAiIsMeasuredNoBenefit(
            verdict.Ready, verdict.Accepted, verdict.Reason, out bool noBenefit) && noBenefit;

    internal static int NextFailureCount(int current) =>
        RustNativeCore.TryAiNextFailureCount(current, out int next) ? next : Math.Max(0, current);

    internal static TimeSpan RetryCooldown(int failureCount) =>
        RustNativeCore.TryAiRetryCooldownTicks(failureCount, out long ticks)
            ? TimeSpan.FromTicks(ticks)
            : TimeSpan.FromDays(7);

    internal static bool ShouldDeferForCooldown(AiSystemRuntimeItemState state, DateTime nowUtc) =>
        !RustNativeCore.TryAiShouldDeferForCooldown(
            RustNativeCore.ToEvidence(state), nowUtc.Ticks, (byte)nowUtc.Kind, out bool defer) ||
        defer;

    internal static int RollbacksAfterRestore(int previous, bool externallyNeeded) =>
        RustNativeCore.TryAiRollbacksAfterRestore(previous, externallyNeeded, out int rollbacks)
            ? rollbacks
            : Math.Max(0, previous);

    internal static TimeSpan RestoreCooldown(int rollbackCount, bool externallyNeeded) =>
        RustNativeCore.TryAiRestoreCooldownTicks(rollbackCount, externallyNeeded, out long ticks)
            ? TimeSpan.FromTicks(ticks)
            : TimeSpan.FromHours(6);

    internal static AiSystemRuntimeItemState AfterRestoreEvidence(
        AiSystemRuntimeItemState state, bool externallyNeeded)
    {
        if (RustNativeCore.TryAiAfterRestoreEvidence(
                externallyNeeded,
                state.LastVerifiedBenefitAbsolute, state.LastVerifiedBenefitPercent,
                state.LastVerifiedAvailableRamBenefitMiB, state.LastBenefitVerifiedUtc,
                out double abs, out double percent, out double? ram, out DateTime? proof))
            return state with
            {
                PerformanceVerified = false,
                LastVerifiedBenefitAbsolute = abs,
                LastVerifiedBenefitPercent = percent,
                LastVerifiedAvailableRamBenefitMiB = ram,
                LastBenefitVerifiedUtc = proof
            };
        // Fail closed: no unverified benefit may keep ranking a candidate.
        return state with
        {
            PerformanceVerified = false,
            LastVerifiedBenefitAbsolute = 0,
            LastVerifiedBenefitPercent = 0,
            LastVerifiedAvailableRamBenefitMiB = null,
            LastBenefitVerifiedUtc = null
        };
    }

    internal static string RunFunctionalSmoke()
    {
        // Every candidate must eventually lead the pass, including those at
        // the end of each allowlist. Within one pass no entry can disappear.
        foreach (int count in new[] { 0, 1, 3, 14, 20 })
        {
            int start = 0;
            for (int cycle = 0; cycle < count; cycle++)
            {
                var seen = new bool[count];
                for (int offset = 0; offset < count; offset++)
                {
                    int index = IndexAt(start, offset, count);
                    if (index < 0 || index >= count || seen[index])
                        throw new InvalidOperationException("AI candidate exploration skipped or duplicated a target.");
                    seen[index] = true;
                }
                if (start != cycle)
                    throw new InvalidOperationException("AI candidate selection starved the later targets.");
                start = NextCursor(start, count);
            }
            if (start != 0)
                throw new InvalidOperationException("AI candidate rotation did not wrap safely.");
        }

        AiMaintenanceFeedbackVerdict noGain = new(true, false,
            "No repeatable background-load benefit (2.00% -> 2.05%)", -2.5, -0.05);
        AiMaintenanceFeedbackVerdict noise = new(true, false,
            "Candidate feedback is noisy: spread 3.0", 0, 0);
        AiMaintenanceFeedbackVerdict gain = new(true, true,
            "A/B/A confirmed", 12, 0.2);
        AiMaintenanceFeedbackVerdict referenceMiss = new(true, false,
            "Candidate did not beat restored reference (1.2% vs 1.1%)", -9, -0.1);
        return RunFunctionalSmokePhase(noGain, noise, gain, referenceMiss);
    }
}