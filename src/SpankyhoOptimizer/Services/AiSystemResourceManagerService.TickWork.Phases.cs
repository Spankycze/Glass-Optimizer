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

    private async Task<bool> TickRecoveryPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, double loadPercent, bool realIdle)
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
                    return true;
                }
            }
        return false;
    }

    private async Task<bool> TickAiOffPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, double loadPercent, bool realIdle)
    {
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
                return true;
            }
        return false;
    }

    private async Task<(bool Handled, bool SafeMaintenanceWindow)> TickWindowPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, DateTime now, double loadPercent, bool realIdle,
        bool powerTelemetryComparable, AiSystemSmoothnessHealth? smoothnessSnapshot, bool comparableQuietSample,
        bool decisionAllowed, bool pendingManagedTrial, bool stopUnsafeTrials, bool pendingUnsafeTrial)
    {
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
                return (true, safeMaintenanceWindow);
            }
        return (false, safeMaintenanceWindow);
    }
}

