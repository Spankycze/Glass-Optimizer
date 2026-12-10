using System;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public static partial class AiSharedDecisionContextService
{

    public static AiSharedDecisionContext UpdatePhase2(AiWorkloadClass workload, bool realIdle, bool gameActive, double loadPercent, AiSelfOptimizationHealth? selfHealth, DateTime now, bool requireFreshSelfHealth, bool utcTimestamp, bool trustedOverhead, int confidence, int interval, bool allow, double roundedLoad, double roundedPressure, string resolvedReason)
    {
        if (RustNativeCore.TryAiDecisionCompute(
                (int)workload, realIdle, gameActive, loadPercent,
                now.Ticks, (byte)now.Kind,
                selfHealth is not null,
                selfHealth?.UpdatedUtc.Ticks ?? 0,
                (byte)(selfHealth?.UpdatedUtc.Kind ?? DateTimeKind.Unspecified),
                selfHealth?.PressureScore ?? 0,
                selfHealth?.MaintenanceIntervalSeconds ?? 0,
                requireFreshSelfHealth, trustedOverhead,
                out confidence, out interval, out allow,
                out roundedLoad, out roundedPressure, out int reasonCode))
        {
            resolvedReason = RustNativeCore.AiDecisionReasonText(reasonCode);
        }
        else
        {
            // Fail closed: publish an explicitly unauthorized snapshot rather
            // than re-implementing the admission decision in managed code.
            confidence = 0;
            interval = 60;
            allow = false;
            roundedLoad = -1;
            roundedPressure = 0;
            resolvedReason = "native decision core unavailable";
        }

        // Immutable record reuse on identical FanAgent ticks avoids an
        // allocation every 1-5 seconds. The capped 4s age always leaves
        // generous headroom for AllowsMutation's 15-second freshness gate.
        // Any changed CPU/workload/permission publishes immediately.
        while (true)
        {
            AiSharedDecisionContext? previous = Volatile.Read(ref _current);
            // Parallel producers may finish out of order. An older sample
            // must not replace newer idle/foreground evidence and authorize
            // a different trial. Keep the existing timestamp on clock rollback;
            // the consumer's UTC freshness guard then fails closed.
            if (previous != null && utcTimestamp &&
                previous.UpdatedUtc.Kind == DateTimeKind.Utc &&
                now < previous.UpdatedUtc)
                return previous;
            if (previous != null && utcTimestamp &&
                previous.UpdatedUtc.Kind == DateTimeKind.Utc &&
                now - previous.UpdatedUtc <= TimeSpan.FromSeconds(4) &&
                now >= previous.UpdatedUtc &&
                previous.Workload == workload &&
                previous.RealIdle == realIdle &&
                previous.GameActive == gameActive &&
                previous.LoadPercent == roundedLoad &&
                previous.SelfPressureScore == roundedPressure &&
                previous.MaintenanceIntervalSeconds == interval &&
                previous.Confidence == confidence &&
                previous.AllowBackgroundMutation == allow &&
                string.Equals(previous.Reason, resolvedReason, StringComparison.Ordinal))
                return previous;

            var next = new AiSharedDecisionContext(
                now, workload, realIdle, gameActive, roundedLoad, roundedPressure,
                interval, confidence, allow, resolvedReason);
            // A blind Volatile.Write could undo another producer's more recent
            // publish between its read and write. Retry only on CAS contention.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _current, next, previous), previous))
                return next;
        }
    }
}
