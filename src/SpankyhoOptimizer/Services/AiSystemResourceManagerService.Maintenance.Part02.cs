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
    private void AbandonExternallyOverriddenServiceTrial(
        AiSystemRuntimeItemState state, string phase,
        ServiceControllerStatus liveStatus, int liveStart,
        string reason, DateTime nowUtc)
    {
        // If AI changed Automatic (2) to Demand (3) for Candidate B and
        // Windows restarted it, repair only AI's own start-mode change.
        // Do not start/stop the externally controlled service. If its mode
        // differs from the AI-applied value, leave the user/OS choice intact.
        if (phase.Equals("CandidateB", StringComparison.OrdinalIgnoreCase) &&
            state.OriginalServiceStart == 2 && liveStart == 3)
        {
            // The service was externally reactivated. Undo ONLY AI's own
            // Automatic->Demand write, confirming ownership immediately
            // before the mutation and readback before relinquishing journal.
            int actualMode = ReadServiceStartType(state.Id);
            if (actualMode == 3)
            {
                WriteServiceStartType(state.Id, 2);
                if (AiMaintenanceReferenceTransitionPolicy.ServiceRestoreReadbackReason(
                        state.OriginalServiceStart, ReadServiceStartType(state.Id),
                        false, liveStatus) is string wakeFailure)
                    throw new InvalidOperationException(
                        "external service wake restore readback: " + wakeFailure);
            }
            else if (actualMode != 2)
                throw new InvalidOperationException(
                    "external service start mode changed during AI wake restoration");
        }

        bool osNeeded = AiMaintenanceTrialConsistencyPolicy.IsExternalNeed(
            phase, liveStatus == ServiceControllerStatus.Running);
        int learnedRollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
            state.Rollbacks, osNeeded);
        _items[Key(state.Kind, state.Id)] = ClearVerifiedTrial(
            AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                AiMaintenanceOwnershipPolicy.Relinquish(
                    state, nowUtc,
                    "external service change during A/B/A; AI yielded",
                    TimeSpan.FromHours(12)),
                osNeeded) with
        {
            Rollbacks = learnedRollbacks,
            BlockedReason = "external service change during A/B/A; AI yielded",
            CooldownUntilUtc = nowUtc.AddHours(12),
            LastAction = reason,
            LastChangedUtc = nowUtc
        });
        _lastAction = $"Service {state.Id}: AI yielded to external change";
        AppendAction("service", state.Id, "external override", reason);
        LogService.Info("ai-system",
            $"AI_SYSTEM_TRIAL_EXTERNAL_SERVICE_OVERRIDE id={state.Id} phase={phase} " +
            $"status={liveStatus} learnedRollbacks={learnedRollbacks} reason={reason}");
    }

    private void AbandonExternallyOverriddenTaskTrial(
        AiSystemRuntimeItemState state, string reason, string phase,
        bool active, DateTime nowUtc)
    {
        // No Task Scheduler write: external/manual decisions are authoritative.
        // The AI must stop claiming ownership or verified performance.
        bool externallyNeeded = AiMaintenanceTrialConsistencyPolicy.IsExternalNeed(
            phase, active);
        _items[Key(state.Kind, state.Id)] = ClearVerifiedTrial(
            AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                AiMaintenanceOwnershipPolicy.Relinquish(
                    state, nowUtc,
                    "external override during A/B/A; AI will not reapply",
                    TimeSpan.FromHours(12)),
                externallyNeeded) with
        {
            Rollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                state.Rollbacks, externallyNeeded),
            BlockedReason = "external override during A/B/A; AI will not reapply",
            CooldownUntilUtc = nowUtc.AddHours(12),
            LastAction = reason,
            LastChangedUtc = nowUtc
        });
        _lastAction = $"Task {ShortTask(state.Id)}: AI yielded to external override";
        AppendAction("task", state.Id, "external override", reason);
        LogService.Info("ai-system", $"AI_SYSTEM_TRIAL_EXTERNAL_OVERRIDE id={state.Id} reason={reason}");
    }

    private string? TryGetServiceReapplyBlockReason(
        string name, int? expectedOriginalStart = null)
    {
        if (IsCriticalService(name)) return "critical Windows service";
        // The 10-minute ownership cache is observation-only. Immediately
        // before an AI-owned service stop, verify its identity directly from
        // HKLM again; an old positive result must never authorize a write.
        if (!IsWindowsOwnedServiceEntry(name, requireFresh: true))
            return "ownership could not be verified";
        if (AiMaintenanceServiceStartPolicy.BlockReason(
                ReadServiceStartType(name), expectedOriginalStart) is string startModeBlock)
            return startModeBlock;
        using var controller = new ServiceController(name);
        controller.Refresh();
        if (controller.Status != ServiceControllerStatus.Running)
            return "reference service is no longer running";
        if (!controller.CanStop)
            return "service is no longer safely stoppable";
        // Direct probe, not the 30-second observation cache: dependencies may
        // be started by the OS during A/B/A. The NativeCore ABI distinguishes
        // a valid empty result from every error/incomplete read; any error is
        // unknown and blocks this prewrite gate.
        IReadOnlyList<ServiceControllerStatus>? dependentStatuses =
            RustNativeCore.TryGetServiceDependentsStatus(name);
        // NativeCore enumerates SERVICE_ACTIVE, so every returned status
        // (including paused and pending states) must block the stop.
        if (dependentStatuses == null || dependentStatuses.Count > 0)
            return "service now has active/unknown dependents";
        return null;
    }
}
