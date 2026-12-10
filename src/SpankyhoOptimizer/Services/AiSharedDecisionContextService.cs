using System;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed record AiSharedDecisionContext(
    DateTime UpdatedUtc,
    AiWorkloadClass Workload,
    bool RealIdle,
    bool GameActive,
    double LoadPercent,
    double SelfPressureScore,
    int MaintenanceIntervalSeconds,
    int Confidence,
    bool AllowBackgroundMutation,
    string Reason);

public static partial class AiSharedDecisionContextService
{
    // Contexts are immutable snapshots: publish once and read without lock contention.
    private static AiSharedDecisionContext? _current;

    public static AiSharedDecisionContext Update(
        AiWorkloadClass workload,
        bool realIdle,
        bool gameActive,
        double loadPercent,
        AiSelfOptimizationHealth? selfHealth,
        DateTime now,
        bool requireFreshSelfHealth = false)
    {
        // Self-health is sampled periodically; an older or future-dated
        // snapshot is not evidence of the current system pressure. The pure
        // confidence/permission computation lives in the native decision core;
        // only the immutable publication ordering stays managed.
        bool utcTimestamp = now.Kind == DateTimeKind.Utc && now != default;
        bool trustedOverhead = !requireFreshSelfHealth ||
            AiCurrentSelfHealthEvidencePolicy.HasTrustedOverheadSample(selfHealth, now);
        int confidence = 0;
        int interval = 0;
        bool allow = false;
        double roundedLoad = 0;
        double roundedPressure = 0;
        string resolvedReason = string.Empty;
        return UpdatePhase2(workload, realIdle, gameActive, loadPercent, selfHealth, now, requireFreshSelfHealth, utcTimestamp, trustedOverhead, confidence, interval, allow, roundedLoad, roundedPressure, resolvedReason);
    }

    // Pure permission check for the exact rounded snapshot consumers see.
    // Values near strict boundaries are never silently advertised as AUTO.
    internal static bool IsPublishedSnapshotEligible(AiWorkloadClass workload,
        int confidence, bool realIdle, bool gameActive,
        double loadPercent, double selfPressure) =>
        RustNativeCore.TryAiPublishedEligible(
            (int)workload, confidence, realIdle, gameActive,
            loadPercent, selfPressure, out bool eligible) && eligible;

    internal static string RunPublishedPermissionSmoke()
    {
        const AiWorkloadClass idle = AiWorkloadClass.Idle;
        if (!IsPublishedSnapshotEligible(idle, 95, true, false, 69.9, 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, false,
                Math.Round(69.96, 1), 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, false, 70, 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, false, 12, 1.2) ||
            IsPublishedSnapshotEligible(idle, 95, false, false, 12, 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, true, 12, 0.3) ||
            IsPublishedSnapshotEligible(idle, 71, true, false, 12, 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, false, double.NaN, 0.3) ||
            IsPublishedSnapshotEligible(idle, 95, true, false, 12, double.NaN))
            throw new InvalidOperationException(
                "AI Engine 2 published telemetry/permission boundary regressed.");
        _ = RunPublicationOrderingSmoke();
        return "AI_SHARED_PUBLISHED_ADMISSION_SMOKE_OK boundary70=true " +
            "selfPressure=true staleProducerRejected=true invalidUtcRejected=true writes=0";
    }

    // Synthetic snapshots only. Preserve any prior context if invoked in a
    // host running diagnostics; never touch OS settings or a user journal.
    private static string RunPublicationOrderingSmoke()
    {
        AiSharedDecisionContext? original = Volatile.Read(ref _current);
        DateTime t = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        try
        {
            Volatile.Write(ref _current, null);
            var first = Update(AiWorkloadClass.Idle, true, false, 12, null, t);
            var active = Update(AiWorkloadClass.Game, false, true, 78, null,
                t.AddSeconds(2));
            var lateOld = Update(AiWorkloadClass.Idle, true, false, 12, null,
                t.AddSeconds(1));
            if (!first.AllowBackgroundMutation || active.AllowBackgroundMutation ||
                !ReferenceEquals(lateOld, active) || !ReferenceEquals(Read(), active))
                throw new InvalidOperationException("An out-of-order AI producer overwrote newer foreground evidence.");
            var invalidUtc = Update(AiWorkloadClass.Idle, true, false, 12, null,
                DateTime.SpecifyKind(t.AddSeconds(3), DateTimeKind.Unspecified));
            if (invalidUtc.AllowBackgroundMutation || invalidUtc.Confidence != 0 ||
                AiEngine2DecisionPolicy.Evaluate(invalidUtc, t.AddSeconds(3)).Phase !=
                    AiEngine2Phase.AwaitingTelemetry)
                throw new InvalidOperationException("Non-UTC AI producer authorized a background mutation.");
            var recovered = Update(AiWorkloadClass.Idle, true, false, 12, null,
                t.AddSeconds(4));
            if (!recovered.AllowBackgroundMutation ||
                !ReferenceEquals(Read(), recovered))
                throw new InvalidOperationException("Valid UTC AI producer could not recover publication.");
        }
        finally
        {
            Volatile.Write(ref _current, original);
        }
        return "AI_SHARED_PUBLICATION_ORDER_SMOKE_OK";
    }

    public static AiSharedDecisionContext? Read() => Volatile.Read(ref _current);

    // Unified read-only AI Engine 2.0 decision for diagnostics and future trials.
    internal static AiEngine2Decision ReadEngine2Decision(DateTime nowUtc) =>
        AiEngine2DecisionPolicy.Evaluate(Volatile.Read(ref _current), nowUtc);

    public static bool AllowsMutation(int minimumConfidence = 72)
    {
        // No second, looser mutation gate: manual tweak experiments, service
        // and task A/B/A decisions must all obey the SAME Engine 2 policy,
        // including fresh idle/game evidence and exclusive trial ownership.
        var decision = ReadEngine2Decision(DateTime.UtcNow);
        return decision.Phase == AiEngine2Phase.EligibleForMeasuredTrial &&
            decision.Confidence >= Math.Max(72, minimumConfidence);
    }
}