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
            _maintenanceWriteFaulted = false;
            // An agent restart loses the measurement continuity between
            // A/B/A samples. Never reuse incomplete samples persisted by a
            // previous process to claim a verified Windows optimization.
            if (_recoverInterruptedTrials)
            {
                await RecoverInterruptedMaintenanceTrialsAsync(token).ConfigureAwait(false);
                _recoverInterruptedTrials =
                    AiPendingTrialSelectionPolicy.HasInterruptedOrPendingJournal(_items.Values);
                // A recovery checkpoint with an already durable identical
                // journal is successful. Prepare/serialize it only once:
                // the old pre-check duplicated sorting and JSON serialization.
                if (!PersistItems(writeAhead: true, unchangedIsSuccess: true))
                {
                    _recoverInterruptedTrials = true;
                    _maintenanceWriteFaulted = true;
                }
                if (_recoverInterruptedTrials)
                {
                    // A failed readback/recovery must never fall through to
                    // ordinary A/B/A sampling or fresh Windows mutations.
                    WriteHealth(config, loadPercent, false, realIdle);
                    return;
                }
            }

            if (!config.Enabled)
            {
                // OFF is also a journal mutation: restoring owned service,
                // task or driver state changes ownership evidence. Persist
                // the outcome before returning, otherwise a later restart
                // could still claim that already-restored resources are owned.
                try
                {
                    await RestoreAllAsync(token, includePerformanceTrials: false).ConfigureAwait(false);
                }
                finally
                {
                    // Even cancellation or an unexpected exception can
                    // follow one completed restore. Never lose its journal.
                    if (!PersistItems(unchangedIsSuccess: true))
                    {
                        _maintenanceWriteFaulted = true;
                        _lastError = "AI OFF obnova: stav vlastnictví se nepodařilo uložit.";
                        LogService.Info("ai-system", _lastError);
                    }
                    WriteHealth(config, loadPercent, false, realIdle);
                }
                return;
            }

            if (config.SecurityEnabled)
                await _securityRuntime.TickAsync(true, token).ConfigureAwait(false);
            else
                await _securityRuntime.RestoreAllAsync(token).ConfigureAwait(false);

            // A/B/A is a quiet-maintenance experiment, not a reason to
            // keep a service disabled while the user has become active.
            // Interactive/game transitions abort and restore promptly;
            // background load retains the current sample-quality guard.
            bool hadPendingFeedback = pendingManagedTrial &&
                await EvaluatePendingMaintenanceFeedbackAsync(
                    comparableQuietSample,
                    stopUnsafeTrials,
                    loadPercent,
                    now,
                    smoothnessSnapshot,
                    token).ConfigureAwait(false);

            // Never admit a second Windows mutation in a tick which began
            // with an owned A/B/A trial. Evaluate costly sample stability only
            // after cadence/lease admission, completed feedback, and ALL other
            // strict security/telemetry/user-idle gates. This short-circuit
            // cannot authorize a trial on missing evidence.
            // Predictive scheduling: a trial needs a calm A/B/A run. Do not
            // start one when the user is usually active/gaming this or next hour.
            bool preSafeWindow = !pendingManagedTrial && !hadPendingFeedback &&
                powerTelemetryComparable && comparableQuietSample && decisionAllowed;
            bool expectsActivityNow = preSafeWindow && _forecast.ExpectsActivitySoon(DateTime.Now);
            bool stablePressure = preSafeWindow && !expectsActivityNow &&
                AiBackgroundPerformancePolicy.HasStableMeasuredPressure(_quietLoadSamples);
            bool safeMaintenanceWindow = RustNativeCore.TryAiResourceAllowSafeMaintenanceWindow(
                pendingManagedTrial,
                hadPendingFeedback,
                powerTelemetryComparable,
                comparableQuietSample,
                decisionAllowed,
                expectsActivityNow,
                stablePressure,
                out bool nativeSafeWindow)
                ? nativeSafeWindow
                : preSafeWindow && !expectsActivityNow && stablePressure;
            _maintenanceMutationCommitted = pendingManagedTrial || hadPendingFeedback;

            // The emergency CPU-outage path exists to RESTORE an owned
            // Candidate-B experiment. Once handled, skip unrelated discovery
            // and driver/service/task enumeration in this same 5s cycle.
            if (AiMaintenanceCpuAdmissionPolicy.RecoveryOnlyWithoutDiscovery(
                    !stopUnsafeTrials, pendingUnsafeTrial,
                    config.ServicesEnabled, config.ScheduledTasksEnabled,
                    config.OptionalDevicesEnabled))
            {
                WriteHealth(config, loadPercent, false, realIdle);
                return;
            }

            // Keep OBSERVING real service/task/driver usage during active
            // sessions, without starting a new A/B/A or driver disable.
            // Reuse already captured power + FanAgent smoothness evidence;
            // the slow 15-minute cadence prevents heavy foreground probing.
            AiMaintenanceSchedulingPolicy.ActiveObservationDecision observation =
                AiMaintenanceSchedulingPolicy.ActiveObservation(
                    config.Enabled, powerTelemetryComparable, gameActive,
                    loadPercent,
                    AiSystemSmoothnessGuardService.CanStartProbeBaseline(
                        smoothnessSnapshot, now));
            bool allowActiveObservation = observation.Allowed;

            var trackedScopes = AiMaintenanceSchedulingPolicy.TrackedScopes(
                _items.Values, config.ServicesEnabled, config.ScheduledTasksEnabled,
                config.OptionalDevicesEnabled);
            bool serviceFast = trackedScopes.Service;
            bool taskFast = trackedScopes.Task;
            bool driverFast = trackedScopes.Driver;

            async Task ScanServicesScopeAsync()
            {
                if (!config.ServicesEnabled)
                {
                    await RestoreKindAsync("service", token).ConfigureAwait(false);
                    return;
                }

                TimeSpan interval = AiMaintenanceOpportunityPolicy.DiscoveryInterval(
                    "service", _lastServiceScanMs);
                bool deepScan = (safeMaintenanceWindow || allowActiveObservation) &&
                    ShouldRunMonotonicDeepScan(ref _lastServiceDeepScanStamp,
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                        AiMaintenanceSchedulingPolicy.DiscoveryCadence(
                            safeMaintenanceWindow, interval, observation.Cadence));
                var scope = AiMaintenanceSchedulingPolicy.ScopeDecision(
                    serviceFast, deepScan, safeMaintenanceWindow);
                if (!scope.Run) return;

                long started = Stopwatch.GetTimestamp();
                await EvaluateServicesAsync(config, scope.QuietEnough,
                    deepScan, powerStatus, token).ConfigureAwait(false);
                _lastServiceScanMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }

            async Task ScanTasksScopeAsync()
            {
                if (!config.ScheduledTasksEnabled)
                {
                    await RestoreKindAsync("task", token).ConfigureAwait(false);
                    return;
                }

                TimeSpan interval = AiMaintenanceOpportunityPolicy.DiscoveryInterval(
                    "task", _lastTaskScanMs);
                bool deepScan = (safeMaintenanceWindow || allowActiveObservation) &&
                    ShouldRunMonotonicDeepScan(ref _lastTaskDeepScanStamp,
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                        AiMaintenanceSchedulingPolicy.DiscoveryCadence(
                            safeMaintenanceWindow, interval, observation.Cadence));
                var scope = AiMaintenanceSchedulingPolicy.ScopeDecision(
                    taskFast, deepScan, safeMaintenanceWindow);
                if (!scope.Run) return;

                long started = Stopwatch.GetTimestamp();
                await EvaluateTasksAsync(config, scope.QuietEnough,
                    deepScan, powerStatus, token).ConfigureAwait(false);
                _lastTaskScanMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }

            async Task ScanDriversScopeAsync()
            {
                if (!config.OptionalDevicesEnabled)
                {
                    await RestoreKindAsync("driver", token).ConfigureAwait(false);
                    return;
                }

                TimeSpan interval = AdaptiveScanInterval(TimeSpan.FromMinutes(5), _lastDriverScanMs);
                bool deepScan = (safeMaintenanceWindow || allowActiveObservation) &&
                    ShouldRunMonotonicDeepScan(ref _lastDriverDeepScanStamp,
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                        AiMaintenanceSchedulingPolicy.DiscoveryCadence(
                            safeMaintenanceWindow, interval, observation.Cadence));
                var scope = AiMaintenanceSchedulingPolicy.ScopeDecision(
                    driverFast, deepScan, safeMaintenanceWindow);
                if (!scope.Run) return;

                long started = Stopwatch.GetTimestamp();
                EvaluateSafeDrivers(config, quietEnough: scope.QuietEnough, powerStatus);
                _lastDriverScanMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }

            int cycle = _maintenanceKindCursor;
            _maintenanceKindCursor = AiMaintenanceSchedulingPolicy.NextCycle(cycle);
            for (int kindIndex = 0; kindIndex < AiMaintenanceSchedulingPolicy.KindCount; kindIndex++)
            {
                string kind = AiMaintenanceSchedulingPolicy.KindAt(cycle, kindIndex);
                if (kind == "service")
                    await ScanServicesScopeAsync().ConfigureAwait(false);
                else if (kind == "task")
                    await ScanTasksScopeAsync().ConfigureAwait(false);
                else
                    await ScanDriversScopeAsync().ConfigureAwait(false);
            }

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

