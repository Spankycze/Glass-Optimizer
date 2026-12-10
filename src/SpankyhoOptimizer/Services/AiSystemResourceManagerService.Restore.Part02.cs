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
    private async Task RecoverInterruptedMaintenanceTrialsAsync(CancellationToken token)
    {
        IReadOnlyList<AiSystemRuntimeItemState> interrupted =
            AiPendingTrialSelectionPolicy.SnapshotInterruptedJournal(_items.Values);
        for (int index = 0; index < interrupted.Count; index++)
        {
            AiSystemRuntimeItemState state = interrupted[index];
            token.ThrowIfCancellationRequested();
            DateTime now = DateTime.UtcNow;
            string phase = string.IsNullOrWhiteSpace(state.VerificationPhase)
                ? "CandidateB" : state.VerificationPhase;
            try
            {
                bool isUnownedPending = AiMaintenanceWriteAheadPolicy.IsUnownedPending(state);
                bool isPending = !isUnownedPending && AiMaintenanceWriteAheadPolicy.IsPending(state);
                int kindCode = ClassifyItemKind(state.Kind);
                bool isRefA = string.Equals(phase, "ReferenceA", StringComparison.OrdinalIgnoreCase);

                if (isUnownedPending)
                {
                    _lastError = "AI incomplete journal: Windows ownership unconfirmed; " +
                        "automatic changes suspended pending manual review";
                    continue;
                }
                if (isPending)
                {
                    await RecoverWriteAheadIntentAsync(state, now, token).ConfigureAwait(false);
                    continue;
                }

                if (kindCode == RustNativeCore.AiOpsItemKindTask)
                {
                    TaskRuntimeState task = TaskSchedulerComService.GetRuntimeState(state.Id, token);
                    string? taskMismatch = AiMaintenanceTrialConsistencyPolicy.TaskMismatch(task, phase);
                    var recInput = new RustNativeCore.AiInterruptedRecoveryInputNative
                    {
                        HasMismatch = (byte)(taskMismatch is not null ? 1 : 0),
                        OriginalTaskEnabledTrue = (byte)(state.OriginalTaskEnabled == true ? 1 : 0),
                        IsReferenceA = (byte)(isRefA ? 1 : 0),
                        ItemKind = kindCode
                    };
                    int plan = RustNativeCore.TryPlanInterruptedRecovery(in recInput, out int nativePlan)
                        ? nativePlan
                        : taskMismatch is not null
                            ? RustNativeCore.RecoverTaskAbandonMismatch
                            : state.OriginalTaskEnabled == true
                                ? RustNativeCore.RecoverTaskRestoreSchedule
                                : RustNativeCore.RecoverTaskRelinquishUnknownOrig;
                    if (plan == RustNativeCore.RecoverTaskAbandonMismatch)
                    {
                        AbandonExternallyOverriddenTaskTrial(state,
                            "restart: " + taskMismatch, phase, task.Enabled || task.Running, now);
                        continue;
                    }
                    if (plan == RustNativeCore.RecoverTaskRestoreSchedule)
                        RestoreManagedTaskForSchedule(state,
                            "abandoned incomplete A/B/A after agent restart", now, token);
                    else
                        _items[Key(state.Kind, state.Id)] =
                            AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                                "unknown original task state after restart",
                                TimeSpan.FromHours(12));
                    continue;
                }

                using var service = new ServiceController(state.Id);
                service.Refresh();
                int actualStart = ReadServiceStartType(state.Id);
                bool startUnknown = AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(actualStart);
                bool startStillOwned = !startUnknown &&
                    AiMaintenanceOwnershipPolicy.ServiceStartStillOwned(state.OriginalServiceStart, actualStart, phase);
                string? svcMismatch = (!startUnknown && startStillOwned)
                    ? AiMaintenanceTrialConsistencyPolicy.ServiceMismatch(
                        service.Status, actualStart, state.OriginalServiceStart, phase)
                    : null;
                var svcRecInput = new RustNativeCore.AiInterruptedRecoveryInputNative
                {
                    HasMismatch = (byte)(svcMismatch is not null ? 1 : 0),
                    StartUnknown = (byte)(startUnknown ? 1 : 0),
                    StartStillOwned = (byte)(startStillOwned ? 1 : 0),
                    IsReferenceA = (byte)(isRefA ? 1 : 0),
                    ItemKind = kindCode
                };
                int svcPlan = RustNativeCore.TryPlanInterruptedRecovery(in svcRecInput, out int nativeSvcPlan)
                    ? nativeSvcPlan
                    : startUnknown ? RustNativeCore.RecoverSvcThrowUnknownStart
                    : !startStillOwned ? RustNativeCore.RecoverSvcRelinquishExtOverride
                    : svcMismatch is not null ? RustNativeCore.RecoverSvcAbandonMismatch
                    : isRefA ? RustNativeCore.RecoverSvcRelinquishRefARetained
                    : RustNativeCore.RecoverSvcRestoreTrial;

                if (svcPlan == RustNativeCore.RecoverSvcThrowUnknownStart)
                    throw new InvalidOperationException(
                        "restart recovery service Start unreadable; keep durable owner for retry");
                if (svcPlan == RustNativeCore.RecoverSvcRelinquishExtOverride)
                {
                    _items[Key(state.Kind, state.Id)] =
                        AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                            "external service start override after agent restart",
                            TimeSpan.FromHours(12));
                    continue;
                }
                if (svcPlan == RustNativeCore.RecoverSvcAbandonMismatch)
                {
                    AbandonExternallyOverriddenServiceTrial(state, phase,
                        service.Status, actualStart, "restart: " + svcMismatch, now);
                    continue;
                }
                if (svcPlan == RustNativeCore.RecoverSvcRelinquishRefARetained)
                {
                    _items[Key(state.Kind, state.Id)] =
                        AiMaintenanceOwnershipPolicy.Relinquish(state, now,
                            "reference A retained after agent restart",
                            TimeSpan.FromHours(12));
                    continue;
                }

                // Candidate B from a previous process has no trustworthy
                // cross-process A/B/A baseline. Return to Windows' original
                // service state without creating a no-benefit learned failure.
                await RestoreMaintenanceTrialAsync(state,
                    "incomplete A/B/A after agent restart", token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _lastError = "AI restart recovery: " + ex.GetBaseException().Message;
                LogService.Error("ai-system",
                    "AI restart recovery failed; retry on next maintenance tick", ex);
            }
        }
        _quietLoadSamples.Clear();
    }


}
