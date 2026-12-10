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

    private bool HandleDriverAttachedPhasePhase(
        int disposition, string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver, bool quietEnough)
    {
        switch (disposition)
        {
        case RustNativeCore.DriverDispRestoreAttachedDevice:
        {
            DriverRegistrySnapshot freshRestore = ReadDriverRegistrySnapshot(name);
            if (!CanRestoreDriverProvenance(
                    freshRestore.Installed, freshRestore.WindowsOwned,
                    freshRestore.Type, freshRestore.Start, start))
            {
                SetBlocked("driver", name,
                    "obnova připojeného ovladače blokována: identita se změnila; ruční kontrola nutná");
                return true;
            }
            int restoreStart = state.OriginalServiceStart!.Value;
            WriteServiceStartType(name, restoreStart);
            int confirmedDriverStart = ReadServiceStartType(name);
            if (AiMaintenanceWriteAheadPolicy.DriverRestoreReadbackReason(
                    restoreStart, confirmedDriverStart) is string restoreFailure)
                throw new InvalidOperationException(
                    "AI reattached driver restore readback: " + restoreFailure);
            DateTime restoredAt = DateTime.UtcNow;
            int learned = AiMaintenanceCandidatePolicy.RollbacksAfterRestore(
                state.Rollbacks, externallyNeeded: true);
            _items[Key("driver", name)] =
                AiMaintenanceCandidatePolicy.AfterRestoreEvidence(
                    AiMaintenanceOwnershipPolicy.Relinquish(
                        state, restoredAt,
                        "device attached again; AI restored driver",
                        TimeSpan.FromHours(24)),
                    externallyNeeded: true) with
                {
                    Rollbacks = learned,
                    LastAction = "restored because device became attached"
                };
            _restoredCount++;
            _lastAction = $"Driver {name}: attached device detected -> restored";
            AppendAction("driver", name, "restored", "device attached after AI disable");
            LogService.Info("ai-system",
                $"AI_SYSTEM_DRIVER_RESTORE name={name} reason=device_attached start={restoreStart}");
            return true;
        }
        case RustNativeCore.DriverDispBlockAttachedMissingOriginal:
            SetBlocked("driver", name, "device attached but original driver start mode unknown; manual recovery required");
            return true;
            default:
                return false;
        }
    }
}

