using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    private static AiSystemRuntimeItemState CheckOrderedRankingCases(DateTime now)
    {
        var result = CheckOrderedRankingSetupCases(now);
        return CheckOrderedRankingAssertions(result.OldWin, result.Prioritized, result.MemoryTie, result.ChainedRam, result.StaleRam, result.WeakerCpu, result.Freshest, result.Repeatable, result.ClearCpuWin, result.HourlyFresh, result.ExploreOrder, result.ExploreTaskOrder, result.EqualFailures, result.WinnerAndExplore, result.ForeignHistory, now);
    }

    private static void CheckQuietEpochCases(DateTime now, AiSystemRuntimeItemState oldWin)
    {
        // A stable quiet epoch can contribute limited observation time to
        // a newly seen candidate, but each target needs fresh eligibility.
        DateTime quietStarted = now.AddMinutes(-2);
        var epochSamples = new Queue<AiBackgroundLoadSample>();
        AiBackgroundPerformancePolicy.AddSample(epochSamples, true, 1.3, quietStarted);
        DateTime? epoch = NextQuietEpochStart(null, epochSamples, true, quietStarted);
        AiBackgroundPerformancePolicy.AddSample(epochSamples, true, 1.35,
            quietStarted.AddSeconds(30));
        DateTime? unchanged = NextQuietEpochStart(epoch, epochSamples, true,
            quietStarted.AddSeconds(30));
        var freshEpoch = new Queue<AiBackgroundLoadSample>();
        AiBackgroundPerformancePolicy.AddSample(freshEpoch, true, 1.4, now);
        DateTime? afterGap = NextQuietEpochStart(unchanged, freshEpoch, true, now);
        // Proven task observation must use a task-owned history record; a
        // service win is deliberately ineligible for the shortened task path.
        var provenTask = oldWin with { Kind = "task" };
        DateTime taskReady = CandidateObservationStart(now, quietStarted, null,
            180, "task", provenTask);
        DateTime serviceReady = CandidateObservationStart(now, quietStarted, null,
            180, "service", oldWin);
        if (epoch != quietStarted || unchanged != quietStarted ||
            afterGap != now ||
            NextQuietEpochStart(afterGap, freshEpoch, false, now) != null ||
            NextQuietEpochStart(epoch, epochSamples, true,
                DateTime.SpecifyKind(now, DateTimeKind.Unspecified)) != null ||
            NextQuietEpochStart(DateTime.SpecifyKind(quietStarted, DateTimeKind.Local),
                epochSamples, true, now) != now ||
            CandidateObservationStart(now, quietStarted, null, 180, "service",
                oldWin) != now.AddSeconds(-45) ||
            taskReady != now.AddSeconds(-30) ||
            serviceReady != now.AddSeconds(-45) ||
            CandidateObservationStart(now, quietStarted, taskReady, 180, "task",
                provenTask) != taskReady ||
            CandidateObservationStart(now, quietStarted,
                DateTime.SpecifyKind(taskReady, DateTimeKind.Unspecified), 180,
                "task", provenTask) != now.AddSeconds(-30) ||
            CandidateObservationStart(now, quietStarted,
                DateTime.SpecifyKind(taskReady, DateTimeKind.Local), 180,
                "task", provenTask) != now.AddSeconds(-30) ||
            CandidateObservationStart(now, now.AddSeconds(-10), taskReady, 180,
                "task", provenTask) != now.AddSeconds(-10) ||
            CandidateObservationStart(now, quietStarted, now.AddDays(-1), 180,
                "task", provenTask) != taskReady ||
            CandidateObservationStart(now, quietStarted, null, 240, "task",
                oldWin) != now ||
            CandidateObservationStart(now, now.AddMinutes(1), null, 180,
                "task", oldWin) != now ||
            CandidateObservationStart(now, DateTime.SpecifyKind(quietStarted, DateTimeKind.Unspecified),
                null, 180, "task", provenTask) != now ||
            CandidateObservationStart(now, DateTime.SpecifyKind(quietStarted, DateTimeKind.Local),
                null, 180, "service", oldWin) != now ||
            CandidateObservationStart(DateTime.SpecifyKind(now, DateTimeKind.Unspecified),
                quietStarted, null, 180, "task", provenTask).Kind != DateTimeKind.Unspecified)
            throw new InvalidOperationException(
                "AI quiet-epoch observation credit crossed a gap or skipped fresh eligibility.");
    }
}

