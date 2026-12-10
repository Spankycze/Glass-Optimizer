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

    private async Task<(int Flow, ServiceController Controller)> EvaluateServiceGateAsync(bool quietEnough, CancellationToken token, string name, AiSystemRuntimeItemState state, ServiceControllerStatus status, bool statusRunning)
    {
        using var controller = new ServiceController(name);
        int managedLiveStart = state.Managed && state.Sleeping
            ? ReadServiceStartType(name) : -1;
        string? cachedWakeDecision = state.Managed && state.Sleeping && statusRunning && managedLiveStart >= 0
            ? AiVerifiedServiceHoldPolicy.WakeupDecision(state.OriginalServiceStart, managedLiveStart)
            : null;
        bool cachedStartStillOwned = !(state.Managed && state.Sleeping && state.PerformanceVerified) ||
            AiVerifiedServiceHoldPolicy.ServiceStartModeStillOwned(state.OriginalServiceStart, managedLiveStart);
        bool cachedShouldRelease = AiVerifiedServiceHoldPolicy.ShouldRelease(state, DateTime.UtcNow);
        bool cachedRecentDemand = !state.Managed && AiOptionalServiceDemandPolicy.HasRecentDemand(state, DateTime.UtcNow);
        bool needStopCheck = !cachedShouldRelease && !cachedRecentDemand && quietEnough && statusRunning &&
            !(state.Managed && state.Sleeping);
        bool canStop = !needStopCheck || controller.CanStop;
        bool dependentRunning = needStopCheck && canStop && HasRunningDependents(controller, name);

        var postInput = new RustNativeCore.AiServicePostControllerInputNative
        {
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            PerformanceVerified = (byte)(state.PerformanceVerified ? 1 : 0),
            StatusRunning = (byte)(statusRunning ? 1 : 0),
            WakeupRestoreOwned = (byte)(cachedWakeDecision == "restore-owned" ? 1 : 0),
            StartModeStillOwned = (byte)(cachedStartStillOwned ? 1 : 0),
            ShouldReleaseHold = (byte)(cachedShouldRelease ? 1 : 0),
            HasRecentDemand = (byte)(cachedRecentDemand ? 1 : 0),
            QuietEnough = (byte)(quietEnough ? 1 : 0),
            CanStop = (byte)(canStop ? 1 : 0),
            HasRunningDependents = (byte)(dependentRunning ? 1 : 0),
            LiveStart = managedLiveStart
        };
        if (RustNativeCore.TryEvaluateServicePostControllerGate(in postInput, out int postGate))
        {
            if (postGate == RustNativeCore.SvcPostBlockUnknownStartRetain)
            {
                SetBlocked("service", name,
                    "live service Start unreadable; AI journal retained for safe retry");
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostWakeupRelinquishExternal)
            {
                string wakeDecision = cachedWakeDecision ?? AiVerifiedServiceHoldPolicy.WakeupDecision(
                    state.OriginalServiceStart, managedLiveStart);
                DateTime releasedAt = DateTime.UtcNow;
                int learned = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                    state.Rollbacks, externallyNeeded: true);
                _items[Key("service", name)] =
                    AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                        AiMaintenanceOwnershipPolicy.Relinquish(
                            state, releasedAt,
                            "service restarted; start mode " + wakeDecision,
                            TimeSpan.FromHours(12)) with { Rollbacks = learned },
                        externallyNeeded: true);
                _restoredCount++;
                _lastAction = $"Service {name}: Windows start preference preserved";
                AppendAction("service", name, "external service restart",
                    "AI relinquished without Start write: " + wakeDecision);
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostWakeupRestoreOwned)
            {
                await RestoreServiceAsync(state, controller,
                    "service needed again", token).ConfigureAwait(false);
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostVerifiedExternalOverride)
            {
                DateTime overriddenAt = DateTime.UtcNow;
                _items[Key("service", name)] =
                    AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                        AiMaintenanceOwnershipPolicy.Relinquish(
                            state, overriddenAt,
                            "Windows/user changed service Start; AI ownership released",
                            TimeSpan.FromHours(12)),
                        externallyNeeded: true);
                _lastAction = $"Service {name}: external Start preference preserved";
                AppendAction("service", name, "external override",
                    "verified hold released immediately; no service Start write");
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostHoldReleaseCheck)
            {
                controller.Refresh();
                int currentStart = ReadServiceStartType(name);
                if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(currentStart))
                {
                    SetBlocked("service", name,
                        "hold release Start unreadable; original journal retained");
                    return (2, controller);
                }
                if (!AiVerifiedServiceHoldPolicy.ServiceStartModeStillOwned(
                        state.OriginalServiceStart, currentStart))
                {
                    DateTime releasedAt = DateTime.UtcNow;
                    _items[Key("service", name)] =
                        AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                            AiMaintenanceOwnershipPolicy.Relinquish(
                                state, releasedAt,
                                "start mode changed externally; AI yielded",
                                TimeSpan.FromHours(12)),
                            externallyNeeded: true);
                    _lastAction = $"Service {name}: manual/system start preference preserved";
                    AppendAction("service", name, "external override",
                        "start type changed while verified optimization was held");
                }
                else
                {
                    await RestoreServiceAsync(state, controller,
                        "verified service hold expired", token,
                        externallyNeeded: false).ConfigureAwait(false);
                }
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostBlockRecentDemand)
            {
                SetBlocked("service", name,
                    "confirmed recent device use; service trial deferred");
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostResetObservation)
            {
                ResetObservation("service", name);
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostBlockCannotStop)
            {
                SetBlocked("service", name, "service nelze bezpečně zastavit");
                return (2, controller);
            }
            if (postGate == RustNativeCore.SvcPostBlockRunningDependents)
            {
                SetBlocked("service", name, "running dependent service");
                return (2, controller);
            }
        }
        else
        {
            if (state.Managed && state.Sleeping &&
                AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(managedLiveStart))
            {
                SetBlocked("service", name,
                    "live service Start unreadable; AI journal retained for safe retry");
                return (2, controller);
            }
            if (state.Managed && state.Sleeping && status == ServiceControllerStatus.Running)
            {
                string wakeDecision = cachedWakeDecision ?? AiVerifiedServiceHoldPolicy.WakeupDecision(
                    state.OriginalServiceStart, managedLiveStart);
                if (wakeDecision != "restore-owned")
                {
                    DateTime releasedAt = DateTime.UtcNow;
                    int learned = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                        state.Rollbacks, externallyNeeded: true);
                    _items[Key("service", name)] =
                        AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                            AiMaintenanceOwnershipPolicy.Relinquish(
                                state, releasedAt,
                                "service restarted; start mode " + wakeDecision,
                                TimeSpan.FromHours(12)) with { Rollbacks = learned },
                            externallyNeeded: true);
                    _restoredCount++;
                    _lastAction = $"Service {name}: Windows start preference preserved";
                    AppendAction("service", name, "external service restart",
                        "AI relinquished without Start write: " + wakeDecision);
                    return (2, controller);
                }
                await RestoreServiceAsync(state, controller,
                    "service needed again", token).ConfigureAwait(false);
                return (2, controller);
            }
            if (state.Managed && state.Sleeping && state.PerformanceVerified && !cachedStartStillOwned)
            {
                DateTime overriddenAt = DateTime.UtcNow;
                _items[Key("service", name)] =
                    AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                        AiMaintenanceOwnershipPolicy.Relinquish(
                            state, overriddenAt,
                            "Windows/user changed service Start; AI ownership released",
                            TimeSpan.FromHours(12)),
                        externallyNeeded: true);
                _lastAction = $"Service {name}: external Start preference preserved";
                AppendAction("service", name, "external override",
                    "verified hold released immediately; no service Start write");
                return (2, controller);
            }
            if (cachedShouldRelease)
            {
                controller.Refresh();
                int currentStart = ReadServiceStartType(name);
                if (AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(currentStart))
                {
                    SetBlocked("service", name,
                        "hold release Start unreadable; original journal retained");
                    return (2, controller);
                }
                if (!AiVerifiedServiceHoldPolicy.ServiceStartModeStillOwned(
                        state.OriginalServiceStart, currentStart))
                {
                    DateTime releasedAt = DateTime.UtcNow;
                    _items[Key("service", name)] =
                        AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                            AiMaintenanceOwnershipPolicy.Relinquish(
                                state, releasedAt,
                                "start mode changed externally; AI yielded",
                                TimeSpan.FromHours(12)),
                            externallyNeeded: true);
                    _lastAction = $"Service {name}: manual/system start preference preserved";
                    AppendAction("service", name, "external override",
                        "start type changed while verified optimization was held");
                }
                else
                {
                    await RestoreServiceAsync(state, controller,
                        "verified service hold expired", token,
                        externallyNeeded: false).ConfigureAwait(false);
                }
                return (2, controller);
            }
            if (cachedRecentDemand)
            {
                SetBlocked("service", name,
                    "confirmed recent device use; service trial deferred");
                return (2, controller);
            }
            if (!quietEnough || status != ServiceControllerStatus.Running)
            {
                ResetObservation("service", name);
                return (2, controller);
            }
            if (!canStop)
            {
                SetBlocked("service", name, "service nelze bezpečně zastavit");
                return (2, controller);
            }
            if (dependentRunning)
            {
                SetBlocked("service", name, "running dependent service");
                return (2, controller);
            }
        }
        return (0, controller);
    }
}

