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
        var (comparableQuietSample, hasNativeTickGates, tickGateMask, experimentActiveBeforeThirdParty, smoothnessFresh90s) = TickGatesComputePhase(config, token, realIdle, loadPercent, cpuEvidenceAvailable, now, gameActive, powerTelemetryComparable, workload, smoothnessSnapshot);
        return await TickGatesThirdPartyPhaseAsync(config, token, realIdle, loadPercent, gameActive, comparableQuietSample, hasNativeTickGates, tickGateMask, experimentActiveBeforeThirdParty, smoothnessFresh90s, smoothnessSnapshot);
    }
}

