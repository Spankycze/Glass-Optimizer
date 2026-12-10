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
    public async Task TickAsync(
        bool realIdle,
        double loadPercent,
        CancellationToken token,
        AdaptivePowerRuntimeStatus? currentPowerStatus = null,
        AiSystemRuntimeConfig? currentAgentConfig = null,
        bool cpuEvidenceAvailable = true)
    {
        var (handledPrep, config, now, powerStatus, _, gameActive, powerTelemetryComparable, workload) =
            PrepareTickCore(realIdle, loadPercent, currentPowerStatus, currentAgentConfig, cpuEvidenceAvailable);
        if (handledPrep) return;
        var smoothnessSnapshot = await TickSubsystemsAsync(config, token, now, gameActive);
        var (handledGates, comparableQuietSample) = await TickGatesPhaseAsync(
            config, token, realIdle, loadPercent, cpuEvidenceAvailable, now, gameActive,
            powerTelemetryComparable, workload, smoothnessSnapshot);
        if (handledGates) return;
        int maintenanceIntervalSeconds = TickCadencePhase(config, now, workload, smoothnessSnapshot);
        var (decisionAllowed, pendingManagedTrial, stopUnsafeTrials, pendingUnsafeTrial, effectiveInterval) =
            TickDecisionPhase(realIdle, loadPercent, cpuEvidenceAvailable, config, now, gameActive,
            powerTelemetryComparable, workload, smoothnessSnapshot, maintenanceIntervalSeconds);

        if (IsWithinMonotonicInterval(_lastTickStamp,
                Stopwatch.GetTimestamp(), Stopwatch.Frequency, effectiveInterval))
            return;
        bool maintenanceLease = config.Enabled;
        if (maintenanceLease && !AiPerformanceExperimentCoordinator.TryAcquire("maintenance"))
            return;
        _lastTickStamp = Stopwatch.GetTimestamp();
        await RunMaintenanceTickAsync(
            config,
            token,
            now,
            loadPercent,
            realIdle,
            gameActive,
            powerStatus,
            powerTelemetryComparable,
            workload,
            smoothnessSnapshot,
            comparableQuietSample,
            decisionAllowed,
            pendingManagedTrial,
            stopUnsafeTrials,
            pendingUnsafeTrial)
            .ConfigureAwait(false);
    }

    // Dedicated CPU-priority OFF path: restore only AI-owned process state,
    // without touching services, tasks, drivers or the power plan.
}
