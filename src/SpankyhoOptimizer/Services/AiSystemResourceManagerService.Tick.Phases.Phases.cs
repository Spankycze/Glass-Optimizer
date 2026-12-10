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

    private (bool ComparableQuietSample, bool HasNativeTickGates, int TickGateMask, bool ExperimentActiveBeforeThirdParty, bool SmoothnessFresh90s) TickGatesComputePhase(
        AiSystemRuntimeConfig config, CancellationToken token, bool realIdle, double loadPercent,
        bool cpuEvidenceAvailable, DateTime now, bool gameActive, bool powerTelemetryComparable,
        AiWorkloadClass workload, AiSystemSmoothnessHealth? smoothnessSnapshot)
    {
        return TickGatesComputePhasePhase(config, token, realIdle, loadPercent, cpuEvidenceAvailable, now, gameActive, powerTelemetryComparable, workload, smoothnessSnapshot);
    }

    private async Task<(bool Handled, bool ComparableQuietSample)> TickGatesThirdPartyPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, bool realIdle, double loadPercent, bool gameActive,
        bool comparableQuietSample, bool hasNativeTickGates, int tickGateMask, bool experimentActiveBeforeThirdParty, bool smoothnessFresh90s, AiSystemSmoothnessHealth? smoothnessSnapshot)
    {
        // Automatic THIRD-PARTY APP usage learning: only noncritical helper
        // services, optional agent tasks and HKCU startup entries. No new
        // schedulers/timers, no process kills and no app restarts. Restoration
        // on actual app use or AI-off is independent of new-trial admission.
        // Process-absence observation does not require a 60-minute run of
        // CPU <=25%. Those normal interactive CPU bursts are unrelated to
        // whether Epic/Discord/etc. are actually running. Observe ONLY
        // when the smoothness snapshot is fresh, normal and non-game;
        // a native startup write still requires <=25% CPU. No service/task
        // stop or priority trial uses the broader observation-only scope.
        bool mayObserveDormantAppStartup = hasNativeTickGates
            ? (tickGateMask & RustNativeCore.AiTickGateMayObserveDormantApp) != 0
            : config.Enabled && config.SelfOptimizationEnabled &&
              !_recoverInterruptedTrials && !gameActive &&
              !experimentActiveBeforeThirdParty &&
              smoothnessSnapshot is {
                  State: "Normal", GameActive: false,
                  CpuLoadPercent: >= 0 and <= 65,
                  FreeRamGiB: >= 1.5
              } &&
              smoothnessFresh90s;
        bool allowInactiveAppStartup = hasNativeTickGates
            ? (tickGateMask & RustNativeCore.AiTickGateAllowInactiveAppStartup) != 0
            : mayObserveDormantAppStartup && smoothnessSnapshot!.CpuLoadPercent <= 25;
        bool canOptimizeThirdPartyNow = hasNativeTickGates
            ? (tickGateMask & RustNativeCore.AiTickGateCanOptimizeThirdPartyNow) != 0
            : comparableQuietSample && realIdle && loadPercent <= 25 &&
              !gameActive && !_recoverInterruptedTrials &&
              !experimentActiveBeforeThirdParty;
        await _thirdPartyIdle.TickAsync(config,
            canOptimizeNow: canOptimizeThirdPartyNow,
            gameActive, token, telemetry: smoothnessSnapshot,
            allowInactiveAppStartup: allowInactiveAppStartup,
            allowInactiveAppObservation: mayObserveDormantAppStartup)
            .ConfigureAwait(false);
        // An active A/B/A service/task experiment must retain its exclusive
        // cross-process lease across periodic ticks. Do not confuse OUR
        // maintenance lease with another host's or another subsystem's trial.
        bool experimentActivePostThirdParty = AiPerformanceExperimentCoordinator.IsActive;
        bool experimentOwnedByMaintenance = experimentActivePostThirdParty &&
            AiPerformanceExperimentCoordinator.IsOwnedBy("maintenance");
        bool blockedByForeignExperiment = RustNativeCore.TryAiResourceEvaluateTickGates(
            new RustNativeCore.AiResourceTickGateNativeInput
            {
                ConfigEnabled = (byte)(config.Enabled ? 1 : 0),
                ExperimentActive = (byte)(experimentActivePostThirdParty ? 1 : 0),
                ExperimentOwnedByMaintenance = (byte)(experimentOwnedByMaintenance ? 1 : 0),
            },
            out int foreignGateMask)
            ? (foreignGateMask & RustNativeCore.AiTickGateBlockedByForeignExperiment) != 0
            : config.Enabled && experimentActivePostThirdParty && !experimentOwnedByMaintenance;
        if (blockedByForeignExperiment)
            return (true, comparableQuietSample);
        return (false, comparableQuietSample);
    }
}

