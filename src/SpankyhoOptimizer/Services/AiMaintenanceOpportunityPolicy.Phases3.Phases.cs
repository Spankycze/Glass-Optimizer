using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    private static (AiSystemRuntimeItemState OldWin, int[] Prioritized, int[] MemoryTie, int[] ChainedRam, int[] StaleRam, int[] WeakerCpu, int[] Freshest, int[] Repeatable, int[] ClearCpuWin, int[] HourlyFresh, int[] ExploreOrder, int[] ExploreTaskOrder, int[] EqualFailures, int[] WinnerAndExplore, int[] ForeignHistory) CheckOrderedRankingSetupCases(DateTime now)
    {
        string[] ids = { "A", "B", "C" };
        var oldWin = new AiSystemRuntimeItemState("service", "B", false, false, "", null,
            null, null, null, false, 0, "verified",
            LastVerifiedBenefitAbsolute: 0.35, LastBenefitVerifiedUtc: now.AddDays(-1));
        var states = new Dictionary<string, AiSystemRuntimeItemState> {
            ["service|B"] = oldWin
        };
        if (OrderedIndices("service", Array.Empty<string>(), 0, states, now).Length != 0)
            throw new InvalidOperationException("Empty candidates incorrectly scheduled.");
        int[] mismatched = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|B"] = oldWin with { Kind = "task" }
            }, now);
        if (mismatched[0] != 2)
            throw new InvalidOperationException("Wrong-kind historic trial was prioritized.");
        int[] prioritized = OrderedIndices("service", ids, 2, states, now);
        var memoryWin = oldWin with { Id = "A", LastVerifiedBenefitAbsolute = 0.33,
            LastVerifiedAvailableRamBenefitMiB = 220 };
        var tieStates = new Dictionary<string, AiSystemRuntimeItemState>(states)
        {
            ["service|A"] = memoryWin
        };
        int[] memoryTie = OrderedIndices("service", ids, 2, tieStates, now);
        int[] chainedRam = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(tieStates)
            {
                ["service|C"] = memoryWin with {
                    Id = "C", LastVerifiedBenefitAbsolute = 0.29,
                    LastVerifiedAvailableRamBenefitMiB = 900 }
            }, now);
        int[] staleRam = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(states)
            {
                ["service|A"] = memoryWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }
            }, now);
        int[] weakerCpu = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(states)
            {
                ["service|A"] = memoryWin with { LastVerifiedBenefitAbsolute = 0.23 }
            }, now);
        // AI learning: a fresh, repeatable 0.33pp win beats an almost equal
        // but five-day-old 0.35pp win with a much larger RAM observation.
        var newerProof = memoryWin with {
            LastVerifiedBenefitAbsolute = 0.33,
            LastVerifiedAvailableRamBenefitMiB = null,
            LastBenefitVerifiedUtc = now.AddHours(-2)
        };
        var olderBigRam = oldWin with {
            LastBenefitVerifiedUtc = now.AddDays(-5),
            LastVerifiedAvailableRamBenefitMiB = 900
        };
        int[] freshest = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof, ["service|B"] = olderBigRam
            }, now);
        // Prior recovery is weaker learning evidence than zero rollbacks,
        // even when the absolute CPU savings are nearly identical.
        int[] repeatable = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = memoryWin with { LastVerifiedAvailableRamBenefitMiB = null },
                ["service|B"] = oldWin with { Rollbacks = 1,
                    LastVerifiedAvailableRamBenefitMiB = 900 }
            }, now);
        // A substantial observed CPU difference (>0.05pp) still dominates:
        // do not let recency or a favorable rollback count erase the delta.
        int[] clearCpuWin = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof with { LastVerifiedBenefitAbsolute = 0.23 },
                ["service|B"] = olderBigRam with { Rollbacks = 1 }
            }, now);
        // Rounded whole days were too coarse: the older 20-hour CPU proof
        // must not outrank the 1-hour proof just because of its larger RAM.
        int[] hourlyFresh = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof with { LastBenefitVerifiedUtc = now.AddHours(-1) },
                ["service|B"] = olderBigRam with { LastBenefitVerifiedUtc = now.AddHours(-20) }
            }, now);
        // Explore never-failed service/task candidates ahead of known
        // no-benefit A/B/A trials after their cooldown, but keep every ID.
        // Original rotating order for cursor 1: B,C,D,A.
        string[] exploreIds = { "A", "B", "C", "D" };
        var failedServiceStates = new Dictionary<string, AiSystemRuntimeItemState> {
            ["service|B"] = oldWin with { FailedBenefitTrials = 2, LastBenefitVerifiedUtc = null },
            ["service|D"] = oldWin with { Id = "D", FailedBenefitTrials = 1,
                LastBenefitVerifiedUtc = null }
        };
        int[] exploreOrder = OrderedIndices("service", exploreIds, 1, failedServiceStates, now);
        int[] exploreTaskOrder = OrderedIndices("task", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["task|B"] = failedServiceStates["service|B"] with { Kind = "task" },
                ["task|D"] = failedServiceStates["service|D"] with { Kind = "task" }
            }, now);
        int[] equalFailures = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState>(failedServiceStates) {
                ["service|B"] = failedServiceStates["service|B"] with { FailedBenefitTrials = 1 }
            }, now);
        int[] winnerAndExplore = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState>(failedServiceStates) {
                ["service|C"] = oldWin with { Id = "C",
                    LastBenefitVerifiedUtc = now.AddHours(-1) }
            }, now);
        int[] foreignHistory = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|B"] = failedServiceStates["service|B"] with { Kind = "task" },
                ["service|D"] = failedServiceStates["service|D"] with { Id = "other" }
            }, now);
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

