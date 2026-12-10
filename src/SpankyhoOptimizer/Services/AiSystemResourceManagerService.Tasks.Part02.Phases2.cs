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

    private async Task RestoreServiceAsyncPhase(AiSystemRuntimeItemState state, ServiceController controller, string reason, CancellationToken token, bool externallyNeeded)
    {
        controller.Refresh();
        int confirmedOriginalStart = ReadServiceStartType(state.Id);
        if (AiMaintenanceReferenceTransitionPolicy.ServiceRestoreReadbackReason(
                state.OriginalServiceStart, confirmedOriginalStart,
                state.WasRunningBefore, controller.Status)
            is string restoreReadbackFailure)
            throw new InvalidOperationException(
                "AI common service restore readback: " + restoreReadbackFailure);

        int rollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(state.Rollbacks, externallyNeeded);
        TimeSpan nextCooldown = AiMaintenanceCandidatePolicy.RestoreCooldown(rollbacks, externallyNeeded);
        DateTime restoredAt = DateTime.UtcNow;
        AiSystemRuntimeItemState releasedEvidence =
            AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                AiMaintenanceOwnershipPolicy.Relinquish(
                    state, restoredAt, "restored: " + reason, nextCooldown),
                externallyNeeded);
        _items[Key("service", state.Id)] = releasedEvidence with
        {
            Rollbacks = rollbacks,
            BlockedReason = externallyNeeded && rollbacks >= 2 ? "opakovaně obnoveno systémem / pravděpodobně potřebné" : string.Empty,
            CooldownUntilUtc = DateTime.UtcNow.Add(nextCooldown),
            LastAction = "restored: " + reason,
            LastChangedUtc = DateTime.UtcNow
        };
        _restoredCount++;
        _lastAction = $"Service {state.Id}: restored";
        AppendAction("service", state.Id, "restored", reason);
        LogService.Info("ai-system", $"AI_SYSTEM_SERVICE_RESTORE name={state.Id} reason={reason}");
        await Task.CompletedTask;
        token.ThrowIfCancellationRequested();
    }
}
