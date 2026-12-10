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

    private async Task<(bool Handled, (int Flow, ServiceController Controller) Value)> EvaluateServiceGateEarlyPhaseAsync(
        int postGate, ServiceController controller, CancellationToken token, string name,
        AiSystemRuntimeItemState state, int managedLiveStart, string? cachedWakeDecision)
    {
        if (postGate == RustNativeCore.SvcPostBlockUnknownStartRetain)
        {
            SetBlocked("service", name,
                "live service Start unreadable; AI journal retained for safe retry");
            return (true, (2, controller));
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
            return (true, (2, controller));
        }
        if (postGate == RustNativeCore.SvcPostWakeupRestoreOwned)
        {
            await RestoreServiceAsync(state, controller,
                "service needed again", token).ConfigureAwait(false);
            return (true, (2, controller));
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
            return (true, (2, controller));
        }
        return (false, default);
    }

    private async Task<(int Flow, ServiceController Controller)> EvaluateServiceGateHoldPhaseAsync(
        int postGate, ServiceController controller, CancellationToken token, string name,
        AiSystemRuntimeItemState state)
    {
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
        return (0, controller);
    }
}

