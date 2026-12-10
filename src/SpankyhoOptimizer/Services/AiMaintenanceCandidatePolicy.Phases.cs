using System;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceCandidatePolicy
{

    internal static string RunFunctionalSmokePhase(AiMaintenanceFeedbackVerdict noGain, AiMaintenanceFeedbackVerdict noise, AiMaintenanceFeedbackVerdict gain, AiMaintenanceFeedbackVerdict referenceMiss)
    {
        if (!IsMeasuredNoBenefit(noGain) || !IsMeasuredNoBenefit(referenceMiss) ||
            IsMeasuredNoBenefit(noise) || IsMeasuredNoBenefit(gain) ||
            NextFailureCount(0) != 1 || NextFailureCount(1) != 2 ||
            NextFailureCount(2) != 3 || NextFailureCount(3) != 3 ||
            RetryCooldown(1) != TimeSpan.FromHours(12) ||
            RetryCooldown(2) != TimeSpan.FromDays(2) ||
            RetryCooldown(3) != TimeSpan.FromDays(7))
            throw new InvalidOperationException("AI measured-outcome learning policy regression.");
        // New learned evidence is durable across agent restarts, while old
        // persisted records lacking the optional field deserialize to zero.
        var currentState = new AiSystemRuntimeItemState(
            "service", "Fixture", false, false, string.Empty,
            null, null, null, null, false, 0, "none") with { FailedBenefitTrials = 2 };
        string currentJson = System.Text.Json.JsonSerializer.Serialize(currentState);
        var restored = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(currentJson);
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(currentJson)!.AsObject();
        legacy.Remove("FailedBenefitTrials");
        var upgraded = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(legacy.ToJsonString());
        if (restored?.FailedBenefitTrials != 2 || upgraded?.FailedBenefitTrials != 0)
            throw new InvalidOperationException("AI learned optimization history was not restart/backward compatible.");
        var managed = new AiSystemRuntimeItemState(
            "task", "Fixture", true, true, string.Empty, null,
            DateTime.UtcNow.AddHours(1), null, true, false, 0, "candidate");
        DateTime testNow = DateTime.UtcNow;
        if (ShouldDeferForCooldown(managed, testNow) ||
            !ShouldDeferForCooldown(managed with { Managed = false }, testNow) ||
            // Reference A remains owned while its task/service is awake.
            // Recovery and verification must not be hidden by cooldown.
            ShouldDeferForCooldown(managed with { Sleeping = false }, testNow) ||
            ShouldDeferForCooldown(managed with {
                Managed = false, PendingMutation = AiMaintenanceWriteAheadPolicy.TaskDisable
            }, testNow) ||
            ShouldDeferForCooldown(managed with {
                Managed = false,
                CooldownUntilUtc = DateTime.SpecifyKind(testNow.AddHours(1), DateTimeKind.Unspecified)
            }, testNow) ||
            ShouldDeferForCooldown(managed with {
                Managed = false,
                CooldownUntilUtc = DateTime.SpecifyKind(testNow.AddHours(1), DateTimeKind.Local)
            }, testNow) ||
            ShouldDeferForCooldown(managed with { CooldownUntilUtc = testNow.AddSeconds(-1) }, testNow) ||
            RollbacksAfterRestore(1, false) != 1 ||
            RollbacksAfterRestore(1, true) != 2 ||
            RollbacksAfterRestore(int.MaxValue, true) != int.MaxValue ||
            RestoreCooldown(1, false) != TimeSpan.FromMinutes(10) ||
            RestoreCooldown(2, true) != TimeSpan.FromHours(6))
            throw new InvalidOperationException(
                "AI managed-resource wakeup or voluntary-restore policy regression.");
        return "AI_CANDIDATE_LEARNING_SMOKE_OK rotation=0,1,3,14,20 " +
            "measuredNoBenefit=true noisySampleNotPenalized=true " +
            "cooldowns=12h,48h,7d durable=true legacyDefaultZero=true managedWakeup=true restoreDoesNotTeachFailure=true writes=0";
    }
}
