using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Distinguishes a previous finite CPU display value from fresh evidence
/// authorizing service/task trials and autonomous scheduling changes.
/// These checks never sample native process counters or allocate.
/// </summary>
internal static class AiMaintenanceCpuAdmissionPolicy
{
    internal static AiWorkloadClass Workload(
        bool cpuEvidenceAvailable, AdaptivePowerRuntimeStatus? power,
        bool realIdle, double loadPercent, DateTime nowUtc) =>
        cpuEvidenceAvailable && AiCpuLoadSelectionPolicy.IsValid(loadPercent)
            ? AiSharedWorkloadPolicy.Resolve(power, realIdle, loadPercent, nowUtc)
            : AiWorkloadClass.Unknown;

    // A read-only background sample may be collected while the user is active,
    // but that activity MUST interrupt service/task A/B/A quiet-epoch credit.
    internal static bool MayAccrueQuietEvidence(
        bool comparable, bool realIdle, bool recoveryPending) =>
        RustNativeCore.TryAiMaintenanceMayAccrueQuietEvidence(
            comparable, realIdle, recoveryPending, out bool allowed)
            ? allowed
            : comparable && realIdle && !recoveryPending;

    // Disabling AI must still reach the previously owned tweak rollback path.
    internal static bool MayQueueTweaks(bool cpuEvidenceAvailable, bool aiEnabled) =>
        RustNativeCore.TryAiMaintenanceMayQueueTweaks(
            cpuEvidenceAvailable, aiEnabled, out bool allowed)
            ? allowed
            : cpuEvidenceAvailable || !aiEnabled;

    internal static bool MustRestoreTrial(
        bool cpuEvidenceAvailable, AiWorkloadClass workload, bool gameActive) =>
        !cpuEvidenceAvailable ||
        AiMaintenanceTrialConsistencyPolicy.MustRestoreForWorkload(workload, gameActive);

    // A still-running A/B/A service/task experiment cannot remain active
    // just because the overall CPU counter is readable. Missing/expired
    // smoothness or a non-Normal state means we cannot verify its safety.
    internal static bool HasTrustedTrialSafetyEvidence(
        bool cpuEvidenceAvailable, AiSystemSmoothnessHealth? smooth, DateTime nowUtc)
    {
        bool shapeMatches = smooth is { State: "Normal", GameActive: false };
        bool evaluateDanger = cpuEvidenceAvailable && shapeMatches;
        bool dangerous = evaluateDanger &&
            AiSystemSmoothnessGuardService.DangerousAfterApplying(smooth, nowUtc);
        return RustNativeCore.TryAiMaintenanceTrialSafetyTrusted(
                cpuEvidenceAvailable, smooth is not null, shapeMatches,
                smooth?.GameActive ?? false, dangerous, out bool trusted)
            ? trusted
            : cpuEvidenceAvailable && shapeMatches && !dangerous;
    }

    internal static bool MustRestoreTrial(
        bool cpuEvidenceAvailable, AiWorkloadClass workload, bool gameActive,
        AiSystemSmoothnessHealth? smooth, DateTime nowUtc) =>
        MustRestoreTrial(cpuEvidenceAvailable, workload, gameActive) ||
        !HasTrustedTrialSafetyEvidence(cpuEvidenceAvailable, smooth, nowUtc);

    // A background-classified session can still have active user input.
    // Do not leave an owned service/task experiment running in that case.
    internal static bool MustRestoreTrial(
        bool cpuEvidenceAvailable, AiWorkloadClass workload, bool gameActive,
        AiSystemSmoothnessHealth? smooth, DateTime nowUtc, bool realIdle)
    {
        if (!realIdle || MustRestoreTrial(cpuEvidenceAvailable, workload, gameActive))
            return true;
        bool trustedSafety = HasTrustedTrialSafetyEvidence(cpuEvidenceAvailable, smooth, nowUtc);
        return RustNativeCore.TryAiMaintenanceMustRestoreTrial(
                cpuEvidenceAvailable, workload, gameActive, trustedSafety, true,
                out bool restore)
            ? restore
            : !trustedSafety;
    }

    // A recovery-only tick should restore owned service/task trials without
    // re-enumerating every unrelated service, task and optional driver.
    // Respect disabled category settings: those require explicit restoration.
    internal static bool RecoveryOnlyWithoutDiscovery(
        bool cpuEvidenceAvailable, bool hadPendingTrial,
        bool servicesEnabled, bool tasksEnabled, bool devicesEnabled) =>
        RustNativeCore.TryAiMaintenanceRecoveryOnlyWithoutDiscovery(
            cpuEvidenceAvailable, hadPendingTrial, servicesEnabled, tasksEnabled,
            devicesEnabled, out bool recoveryOnly)
            ? recoveryOnly
            : !cpuEvidenceAvailable && hadPendingTrial &&
              servicesEnabled && tasksEnabled && devicesEnabled;

    // A crash-recovery journal is more important than NEW autonomous work.
    // Optional baseline/probe/tweak scheduling waits for durable restoration;
    // turning AI OFF must still be allowed to queue owned tweak rollback.
    internal static bool MayStartOptionalWork(bool aiEnabled, bool recoveryPending) =>
        RustNativeCore.TryAiMaintenanceMayStartOptionalWork(
            aiEnabled, recoveryPending, out bool allowed)
            ? allowed
            : aiEnabled && !recoveryPending;

    internal static bool MayQueueTweaksDuringRecovery(
        bool cpuEvidenceAvailable, bool aiEnabled, bool recoveryPending) =>
        RustNativeCore.TryAiMaintenanceMayQueueTweaksDuringRecovery(
            cpuEvidenceAvailable, aiEnabled, recoveryPending, out bool allowed)
            ? allowed
            : (!recoveryPending || !aiEnabled) &&
              MayQueueTweaks(cpuEvidenceAvailable, aiEnabled);

    // Safety recovery outranks adaptive maintenance throttling. If a
    // write-ahead checkpoint/readback failed after a restart, retry via the
    // EXISTING FanAgent callback within 5s, without a new task or timer.
    // This does not permit new Windows changes while recovery remains armed.
    internal static TimeSpan TickInterval(
        int ordinarySeconds, bool cpuEvidenceAvailable, bool pendingTrial,
        bool interruptedRecoveryPending = false)
    {
        if (RustNativeCore.TryAiMaintenanceTickIntervalSeconds(
                ordinarySeconds, cpuEvidenceAvailable, pendingTrial,
                interruptedRecoveryPending, out int seconds))
            return TimeSpan.FromSeconds(seconds);
        int clamped = Math.Clamp(ordinarySeconds, 5, 240);
        return TimeSpan.FromSeconds(interruptedRecoveryPending ||
            (!cpuEvidenceAvailable && pendingTrial) ? 5 : clamped);
    }
}
