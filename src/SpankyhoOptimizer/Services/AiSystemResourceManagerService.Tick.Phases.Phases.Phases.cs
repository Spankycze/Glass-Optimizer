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

    private (bool ComparableQuietSample, bool HasNativeTickGates, int TickGateMask, bool ExperimentActiveBeforeThirdParty, bool SmoothnessFresh90s) TickGatesComputePhasePhase(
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
        return (comparableQuietSample, hasNativeTickGates, tickGateMask, experimentActiveBeforeThirdParty, smoothnessFresh90s);
    }
}

