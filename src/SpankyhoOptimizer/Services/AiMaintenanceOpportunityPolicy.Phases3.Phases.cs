using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    private static (AiSystemRuntimeItemState OldWin, int[] Prioritized, int[] MemoryTie, int[] ChainedRam, int[] StaleRam, int[] WeakerCpu, int[] Freshest, int[] Repeatable, int[] ClearCpuWin, int[] HourlyFresh, int[] ExploreOrder, int[] ExploreTaskOrder, int[] EqualFailures, int[] WinnerAndExplore, int[] ForeignHistory) CheckOrderedRankingSetupCases(DateTime now)
    {
        var (oldWin, prioritized, memoryTie, chainedRam, staleRam, weakerCpu, freshest, repeatable, clearCpuWin, hourlyFresh) = CheckOrderedRankingSetupCasesAPhase(now);
        var (exploreOrder, exploreTaskOrder, equalFailures, winnerAndExplore, foreignHistory) = CheckOrderedRankingSetupCasesBPhase(now, oldWin);
        return (oldWin, prioritized, memoryTie, chainedRam, staleRam, weakerCpu, freshest, repeatable, clearCpuWin, hourlyFresh, exploreOrder, exploreTaskOrder, equalFailures, winnerAndExplore, foreignHistory);
    }

    private static AiSystemRuntimeItemState CheckOrderedRankingAssertions(AiSystemRuntimeItemState oldWin, int[] prioritized, int[] memoryTie, int[] chainedRam, int[] staleRam, int[] weakerCpu, int[] freshest, int[] repeatable, int[] clearCpuWin, int[] hourlyFresh, int[] exploreOrder, int[] exploreTaskOrder, int[] equalFailures, int[] winnerAndExplore, int[] foreignHistory, DateTime now)
    {
        if (hourlyFresh[0] != 0 ||
            !exploreOrder.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !exploreTaskOrder.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !equalFailures.AsSpan().SequenceEqual(new[] { 2, 0, 1, 3 }) ||
            !winnerAndExplore.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !foreignHistory.AsSpan().SequenceEqual(new[] { 1, 2, 3, 0 }) ||
            freshest[0] != 0 || repeatable[0] != 0 || clearCpuWin[0] != 1 ||
            memoryTie[0] != 0 || chainedRam[0] != 0 ||
            staleRam[0] != 1 || weakerCpu[0] != 1 ||
            prioritized.Length != 3 || prioritized[0] != 1 ||
            prioritized[1] == prioritized[2] ||
            !HasRecentProvenBenefit(oldWin, now) ||
            CandidateObservationSeconds(180, "service", oldWin, now) != 75 ||
            CandidateObservationSeconds(180, "task", oldWin with { Kind = "task" }, now) != 60 ||
            CandidateObservationSeconds(180, "service", oldWin with {
                LastBenefitVerifiedUtc = now.AddDays(-2) }, now) != 90 ||
            CandidateObservationSeconds(180, "service", oldWin with {
                LastBenefitVerifiedUtc = now.AddDays(-5) }, now) != 105 ||
            CandidateObservationSeconds(180, "task", oldWin with {
                Kind = "task", LastBenefitVerifiedUtc = now.AddDays(-2) }, now) != 70 ||
            CandidateObservationSeconds(180, "task", oldWin with {
                Kind = "task", LastBenefitVerifiedUtc = now.AddDays(-5) }, now) != 80 ||
            CandidateObservationSeconds(180, "task", oldWin, now) != 90 ||
            CandidateObservationSeconds(240, "task", oldWin, now) != 240 ||
            CandidateObservationSeconds(180, "driver", oldWin, now) != 180 ||
            CandidateObservationSeconds(180, "service",
                oldWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }, now) != 120 ||
            HasRecentProvenBenefit(oldWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }, now) ||
            HasRecentProvenBenefit(oldWin with { FailedBenefitTrials = 2 }, now) ||
            HasRecentProvenBenefit(oldWin with { Id = " " }, now) ||
            HasRecentProvenBenefit(oldWin with { LastVerifiedBenefitAbsolute = double.PositiveInfinity }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc = now.AddHours(2) }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc =
                DateTime.SpecifyKind(now.AddHours(-1), DateTimeKind.Unspecified) }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc =
                DateTime.SpecifyKind(now.AddHours(-1), DateTimeKind.Local) }, now))
            throw new InvalidOperationException(
                $"AI learned benefit priority ignored cooldown or starved targets: " +
                $"memoryTie={memoryTie[0]} chainedRam={chainedRam[0]} staleRam={staleRam[0]} " +
                $"weakerCpu={weakerCpu[0]} prioritized=[{string.Join(',', prioritized)}] " +
                $"serviceObs={CandidateObservationSeconds(180, "service", oldWin, now)} " +
                $"taskObs={CandidateObservationSeconds(180, "task", oldWin with { Kind = "task" }, now)} " +
                $"mismatchTaskObs={CandidateObservationSeconds(180, "task", oldWin, now)}");
        return oldWin;
    }
}

