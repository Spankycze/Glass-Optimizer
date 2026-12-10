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

    private bool HandleDriverFallbackAttachedPhasePhase(string name, AiSystemRuntimeItemState state, int start)
    {
        if (state.Managed && state.Sleeping && start != 4)
        {
            int rollbacks = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                state.Rollbacks, externallyNeeded: true);
            DateTime relinquishedAt = DateTime.UtcNow;
            TimeSpan externalCooldown = rollbacks >= 2
                ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(30);
            _items[Key("driver", name)] =
                AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                    AiMaintenanceOwnershipPolicy.Relinquish(
                        state, relinquishedAt,
                        rollbacks >= 2
                            ? "opakovaně obnoveno systémem / pravděpodobně potřebné"
                            : "systém driver znovu povolil; AI předala řízení",
                        externalCooldown),
                    externallyNeeded: true) with
                {
                    Rollbacks = rollbacks,
                    LastAction = "externally restored / assumed needed"
                };
            _restoredCount++;
            _lastAction = $"Driver {name}: needed again";
            AppendAction("driver", name, "restored externally", rollbacks >= 2
                ? "opakovaně obnoveno systémem"
                : "systém driver znovu povolil");
            return true;
        }
        return false;
    }
}
