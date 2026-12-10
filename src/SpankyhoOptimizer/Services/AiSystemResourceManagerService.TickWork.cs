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

    private async Task RunMaintenanceTickAsync(AiSystemRuntimeConfig config, CancellationToken token, DateTime now, double loadPercent, bool realIdle, bool gameActive, AdaptivePowerRuntimeStatus? powerStatus, bool powerTelemetryComparable, AiWorkloadClass workload, AiSystemSmoothnessHealth? smoothnessSnapshot, bool comparableQuietSample, bool decisionAllowed, bool pendingManagedTrial, bool stopUnsafeTrials, bool pendingUnsafeTrial)
    {
        try
        {
            if (await TickRecoveryPhaseAsync(config, token, loadPercent, realIdle)) return;
            if (await TickAiOffPhaseAsync(config, token, loadPercent, realIdle)) return;
            var (handledWindow, safeMaintenanceWindow) = await TickWindowPhaseAsync(
                config, token, now, loadPercent, realIdle, powerTelemetryComparable,
                smoothnessSnapshot, comparableQuietSample, decisionAllowed,
                pendingManagedTrial, stopUnsafeTrials, pendingUnsafeTrial);
            if (handledWindow) return;
            await TickScansPhaseAsync(
                config, token, now, loadPercent, gameActive, powerStatus,
                powerTelemetryComparable, smoothnessSnapshot, safeMaintenanceWindow);

            bool stateChanged = PersistItems();
            if (config.CloudSyncEnabled &&
                AiCloudProfilePolicy.ShouldBackgroundSync(workload) &&
                AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
                    workload, smoothnessSnapshot, DateTime.UtcNow) &&
                (stateChanged ||
                 !IsWithinMonotonicInterval(_lastCloudSyncStamp,
                     Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                     TimeSpan.FromMinutes(15))))
            {
                AiCloudProfileService.SyncBestEffort(config, _items.Values);
                _lastCloudSyncStamp = Stopwatch.GetTimestamp();
            }
            WriteHealth(config, loadPercent, false, realIdle);
        }
        catch (Exception ex)
        {
            _lastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "AI System Runtime tick failed", ex);
            WriteHealth(config, loadPercent, false, realIdle);
        }
        finally
        {
            // Releasing after EVERY tick creates a race while Candidate B
            // is still held across ticks. Keep the OS-exclusive file lease
            // until the owned measured trial and actionable write-ahead
            // recovery are complete. OFF must ALSO retain an existing lease
            // if the attempted restore failed and an owned change remains.
            // Restoration above may have changed _items during awaits:
            // inspect CURRENT ownership, never pre-await admission results.
            // Lease retention is an OR decision, so a single short-circuit
            // scan skips the redundant second dictionary traversal.
            if (!AiPendingTrialSelectionPolicy.NeedsMaintenanceLease(_items.Values))
                AiPerformanceExperimentCoordinator.Release("maintenance");
        }
    }
}

