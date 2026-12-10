using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    private static string CheckOrderedIndicesCases(DateTime now)
    {
        var oldWin = CheckOrderedRankingCases(now);
        CheckQuietEpochCases(now, oldWin);
        return "AI_ACTIVE_OPPORTUNITY_SMOKE_OK quietSamples=4 quietWindow=2m " +
            "taskObservation=90s serviceObservation=120s fasterDiscovery=true " +
            "provenBenefitPriority=true comparableRamTieBreaker=true " +
            "freshEvidencePreferred=true hourlyRecency=true rollbackHistoryLearned=true " +
            "failedTrialsDeprioritized=true explorationRotationPreserved=true " +
            "cpuBandPreserved=true adaptiveEvidenceAge1d3d7d=true " +
            "provenRetrialService75sTask60s=true " +
            "quietEpochCreditBounded=true interruptedQuietResets=true " +
            "customSettingsKept=true noRelaxedAba=true writes=0";
    }
}

