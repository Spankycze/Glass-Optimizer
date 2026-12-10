using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private int TickCadencePhase(
        AiSystemRuntimeConfig config, DateTime now, AiWorkloadClass workload, AiSystemSmoothnessHealth? smoothnessSnapshot)
    {
        int maintenanceIntervalSeconds = _selfOptimizer.Sample(
            config.Enabled && config.SelfOptimizationEnabled, workload);
        // Only reschedule OWN nonessential work. No OS-wide profile switch.
        maintenanceIntervalSeconds = AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            maintenanceIntervalSeconds, workload,
            smoothnessSnapshot, now);
        // Adaptive scheduling: if learned activity is highly predictable,
        // check less often during known busy periods to save CPU.
        var stats = _forecast.GetStatistics();
        bool expectsActivitySoonForCadence = stats.LearnedHours >= 24 &&
            _forecast.ExpectsActivitySoon(DateTime.Now);
        if (RustNativeCore.TryAiResourceAdjustForecastCadence(
                maintenanceIntervalSeconds, stats.LearnedHours,
                expectsActivitySoonForCadence, out int nativeAdjustedInterval))
        {
            maintenanceIntervalSeconds = nativeAdjustedInterval;
        }
        else if (expectsActivitySoonForCadence)
        {
            // During learned busy hours, stretch interval to reduce overhead
            maintenanceIntervalSeconds = Math.Max(maintenanceIntervalSeconds, Math.Min(maintenanceIntervalSeconds * 2, 240));
        }
        return maintenanceIntervalSeconds;
    }

    private (bool DecisionAllowed, bool PendingManagedTrial, bool StopUnsafeTrials, bool PendingUnsafeTrial, TimeSpan EffectiveInterval) TickDecisionPhase(
        bool realIdle, double loadPercent, bool cpuEvidenceAvailable, AiSystemRuntimeConfig config, DateTime now,
        bool gameActive, bool powerTelemetryComparable, AiWorkloadClass workload,
        AiSystemSmoothnessHealth? smoothnessSnapshot, int maintenanceIntervalSeconds)
    {
        // This FanAgent's self-health is authoritative for autonomous
        // mutations. A disk snapshot from a previous agent process is not
        // trustworthy performance evidence and costs a metadata read on each tick.
        AiSelfOptimizationHealth? selfHealth =
            AiSelfOptimizationService.IsSameProcessHealthFresh(_selfOptimizer.CurrentHealth, now)
                ? _selfOptimizer.CurrentHealth : null;
        AiSharedDecisionContext decisionContext = AiSharedDecisionContextService.Update(
            workload,
            realIdle,
            gameActive,
            loadPercent,
            selfHealth,
            now,
            requireFreshSelfHealth: config.Enabled && config.SelfOptimizationEnabled);
        AiEngine2Decision engine2Decision = AiEngine2DecisionPolicy.Evaluate(decisionContext, now);
        // The status and the actual service/task A/B/A admission must use
        // the same user-idle and Engine 2 eligibility decision.
        bool decisionAllowed = AiMaintenanceOpportunityPolicy.AllowsMeasuredTrial(
            decisionContext, engine2Decision);
        // The regular tick needs the managed A/B/A admission decision;
        // interruption recovery is rare and retains its separate safety
        // probe. Do not add work to normal healthy agent ticks.
        bool pendingManagedTrial =
            AiPendingTrialSelectionPolicy.HasPendingManagedTrial(_items.Values);
        // One decision governs both urgent timing and eventual restoration.
        // Losing valid smoothness or becoming interactive must not wait
        // for a normal 45-240s maintenance interval.
        bool stopUnsafeTrials = AiMaintenancePowerTelemetryPolicy.StopOwnedTrial(
            powerTelemetryComparable,
            AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(
                cpuEvidenceAvailable, workload, gameActive, smoothnessSnapshot, now,
                realIdle));
        // Existing Candidate-B service/task experiments need quick, owned
        // recovery after total CPU telemetry loss. Normal maintenance keeps
        // its longer cadence; an urgent rollback retries at most every 5s.
        bool pendingUnsafeTrial = stopUnsafeTrials && pendingManagedTrial;
        // Quarantined unowned journal intents veto every NEW mutation but
        // cannot be automatically restored. Only owned interrupted work or
        // a failed persistence checkpoint needs the 5-second recovery path.
        // Avoid repeatedly snapshotting an unresolvable journal every 5s.
        bool urgentRecovery = _recoverInterruptedTrials &&
            (_maintenanceWriteFaulted ||
             AiPendingTrialSelectionPolicy.HasActionableRecovery(_items.Values));
        TimeSpan effectiveInterval = AiMaintenanceCpuAdmissionPolicy.TickInterval(
            maintenanceIntervalSeconds, !stopUnsafeTrials, pendingUnsafeTrial,
            urgentRecovery);
        return (decisionAllowed, pendingManagedTrial, stopUnsafeTrials, pendingUnsafeTrial, effectiveInterval);
    }
}

