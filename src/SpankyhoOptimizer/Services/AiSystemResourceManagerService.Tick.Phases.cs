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

    private (bool Handled, AiSystemRuntimeConfig Config, DateTime Now, AdaptivePowerRuntimeStatus? PowerStatus, bool PowerStatusFresh, bool GameActive, bool PowerTelemetryComparable, AiWorkloadClass Workload) PrepareTickCore(
        bool realIdle, double loadPercent, AdaptivePowerRuntimeStatus? currentPowerStatus,
        AiSystemRuntimeConfig? currentAgentConfig, bool cpuEvidenceAvailable)
    {
        AiSystemRuntimeConfig config = currentAgentConfig ??
            AiRuntimeScopePolicy.Sanitize(LoadConfig());
        DateTime now = DateTime.UtcNow;
        // The FanAgent already produced this immutable snapshot moments ago.
        // Avoid re-opening the atomic status JSON on every 1–5s agent tick.
        AdaptivePowerRuntimeStatus? powerStatus =
            !cpuEvidenceAvailable ? null :
            AdaptivePowerRuntimeService.IsStatusFresh(currentPowerStatus, now)
                ? currentPowerStatus
                : AdaptivePowerRuntimeService.ReadStatus();
        bool powerStatusFresh = AdaptivePowerRuntimeService.IsStatusFresh(powerStatus, now);
        bool gameActive = powerStatusFresh && powerStatus?.GameActive == true;
        // The FanAgent CPU estimate and the rounded adaptive-power status
        // must describe the SAME live tick. A recent but unrelated persisted
        // status cannot justify collecting proof or retaining an A/B/A trial.
        bool powerTelemetryComparable = powerStatusFresh &&
            cpuEvidenceAvailable &&
            AiMaintenanceTelemetryAgreementPolicy.Matches(
                powerStatus, loadPercent, realIdle, gameActive, now);
        AiWorkloadClass workload = AiMaintenanceCpuAdmissionPolicy.Workload(
            cpuEvidenceAvailable, powerStatus, realIdle, loadPercent, now);
        // Learn usage habits only from live, comparable evidence.
        if (cpuEvidenceAvailable && powerStatusFresh)
            _forecast.Record(DateTime.Now, !realIdle, gameActive);

        if (!_journalLoadHealthy)
        {
            // Never reinterpret a corrupt/unreadable previous owner snapshot
            // as an empty first-install state. Keep its original file intact.
            _quietLoadSamples.Clear();
            WriteHealth(config, loadPercent, false, realIdle);
            return (true, config, now, powerStatus, powerStatusFresh, gameActive, powerTelemetryComparable, workload);
        }

        return (false, config, now, powerStatus, powerStatusFresh, gameActive, powerTelemetryComparable, workload);
    }

    private async Task<AiSystemSmoothnessHealth?> TickSubsystemsAsync(
        AiSystemRuntimeConfig config, CancellationToken token, DateTime now, bool gameActive)
    {
        bool searchAutomationEnabled = TickSearchOptimization(config);
        TickLocationOptimization(config);
        TickBluetoothOptimization(config);
        await TickUnusedPnpDevicesAsync(config, token).ConfigureAwait(false);
        TickSearchMaintenanceTask(config, token, searchAutomationEnabled);
        (AiSystemSmoothnessHealth? smoothnessSnapshot, bool inventoryPressure) = await TickInventoryAsync(config, token, now, gameActive).ConfigureAwait(false);
        TickOptionalTasks(config, token, inventoryPressure);
        return smoothnessSnapshot;
    }

    private async Task<(bool Handled, bool ComparableQuietSample)> TickGatesPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, bool realIdle, double loadPercent,
        bool cpuEvidenceAvailable, DateTime now, bool gameActive, bool powerTelemetryComparable,
        AiWorkloadClass workload, AiSystemSmoothnessHealth? smoothnessSnapshot)
    {
        bool maintenanceCompatible =
            AiSharedWorkloadPolicy.AllowsBackgroundAutomation(workload);
        bool quietCpuComparable = cpuEvidenceAvailable &&
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                gameActive, realIdle, loadPercent, workload);
        bool smoothnessAllowed = maintenanceCompatible && quietCpuComparable &&
            AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(smoothnessSnapshot, now);
        bool comparableQuietSample =
            AiMaintenancePowerTelemetryPolicy.MayCollectQuietEvidence(
                powerTelemetryComparable,
                maintenanceCompatible && quietCpuComparable && smoothnessAllowed);

        bool mayStartOptionalWork = AiMaintenanceCpuAdmissionPolicy.MayStartOptionalWork(
            config.Enabled, _recoverInterruptedTrials);
        bool experimentActiveBeforeThirdParty = AiPerformanceExperimentCoordinator.IsActive;
        bool smoothnessFresh90s = smoothnessSnapshot != null &&
            AiSystemSmoothnessGuardService.IsFresh(
                smoothnessSnapshot.UpdatedUtc, now, TimeSpan.FromSeconds(90));
        bool hasNativeTickGates = RustNativeCore.TryAiResourceEvaluateTickGates(
            new RustNativeCore.AiResourceTickGateNativeInput
            {
                ConfigEnabled = (byte)(config.Enabled ? 1 : 0),
                SelfOptimizationEnabled = (byte)(config.SelfOptimizationEnabled ? 1 : 0),
                RecoverInterruptedTrials = (byte)(_recoverInterruptedTrials ? 1 : 0),
                GameActive = (byte)(gameActive ? 1 : 0),
                ExperimentActive = (byte)(experimentActiveBeforeThirdParty ? 1 : 0),
                ExperimentOwnedByMaintenance = 0,
                HasSmoothness = (byte)(smoothnessSnapshot != null ? 1 : 0),
                SmoothnessIsNormal = (byte)(smoothnessSnapshot?.State == "Normal" ? 1 : 0),
                SmoothnessGameActive = (byte)(smoothnessSnapshot?.GameActive == true ? 1 : 0),
                SmoothnessIsFresh90s = (byte)(smoothnessFresh90s ? 1 : 0),
                ComparableQuietSample = (byte)(comparableQuietSample ? 1 : 0),
                RealIdle = (byte)(realIdle ? 1 : 0),
                MayStartOptionalWork = (byte)(mayStartOptionalWork ? 1 : 0),
                LoadPercent = loadPercent,
                SmoothnessCpuLoadPercent = smoothnessSnapshot?.CpuLoadPercent ?? 0,
                SmoothnessFreeRamGiB = smoothnessSnapshot?.FreeRamGiB ?? 0,
            },
            out int tickGateMask);

        // Run only the existing actionable SSD safety/repair guardian in a
        // compatible quiet window. The unused Windows baseline report used
        // to schedule expensive read-only WMI/registry work here.
        bool allowStorageGuardian = hasNativeTickGates
            ? (tickGateMask & RustNativeCore.AiTickGateAllowStorageGuardian) != 0
            : mayStartOptionalWork && comparableQuietSample && loadPercent <= 20;
        if (allowStorageGuardian)
            AiStorageGuardianService.ScheduleIfDue(token);

        // Only a truly user-idle interval earns mutation evidence. Read-only
        // background sampling may run while active, but it cannot carry quiet
        // credit into a later unattended service/task A/B/A trial.
        // Interrupted-recovery epochs are always independent.
        bool accrueQuietEvidence = AiMaintenanceCpuAdmissionPolicy.MayAccrueQuietEvidence(
            comparableQuietSample, realIdle, _recoverInterruptedTrials);
        // Observation credit never crosses user input, missed sampling
        // intervals, or backwards OS clock adjustments.
        _quietEpochStartUtc = AiBackgroundPerformancePolicy.AddSampleAndNextQuietEpochStart(
            _quietLoadSamples, _quietEpochStartUtc, accrueQuietEvidence, loadPercent, now);
        // Do not queue new optional Windows tuning from a cached last-known
        // CPU reading. AI-off still queues restoration of owned tweaks.
        if (AiMaintenancePowerTelemetryPolicy.MayQueueTweaks(
                powerTelemetryComparable, cpuEvidenceAvailable, config.Enabled,
                _recoverInterruptedTrials))
            _tweakRuntime.QueueTick(config, realIdle, loadPercent, gameActive, token);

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

