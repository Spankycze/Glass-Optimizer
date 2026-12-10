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

    private async Task TickScansPhaseAsync(
        AiSystemRuntimeConfig config, CancellationToken token, DateTime now, double loadPercent, bool gameActive,
        AdaptivePowerRuntimeStatus? powerStatus, bool powerTelemetryComparable,
        AiSystemSmoothnessHealth? smoothnessSnapshot, bool safeMaintenanceWindow)
    {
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
    }
}

