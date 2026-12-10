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

    private bool HandleDriverFallbackGuardsPhasePhase(string name, AiSystemRuntimeItemState state, int start, DriverRegistrySnapshot driver)
    {
        if (state.Managed && state.Sleeping && start == 4 &&
            !driver.AttachedDevice &&
            AiDriverAutomationPolicy.ShouldRelease(state, DateTime.UtcNow))
        {
            if (state.OriginalServiceStart is int original && original == 3)
            {
                DriverRegistrySnapshot freshRestore = ReadDriverRegistrySnapshot(name);
                if (!CanRestoreDriverProvenance(
                        freshRestore.Installed, freshRestore.WindowsOwned,
                        freshRestore.Type, freshRestore.Start, start))
                {
                    SetBlocked("driver", name,
                        "obnova po expiraci blokována: identita ovladače se změnila; AI záznam zachován");
                    return true;
                }
                WriteServiceStartType(name, original);
                int confirmedDriverStart = ReadServiceStartType(name);
                if (AiMaintenanceWriteAheadPolicy.DriverRestoreReadbackReason(
                        original, confirmedDriverStart) is string restoreFailure)
                    throw new InvalidOperationException(
                        "AI driver hold-expiry readback: " + restoreFailure);
                _items[Key("driver", name)] = AiMaintenanceOwnershipPolicy.Relinquish(
                    state, DateTime.UtcNow, "driver hold expired; original demand start restored",
                    TimeSpan.FromHours(12));
                _restoredCount++;
                AppendAction("driver", name, "restored", "maximum AI hold expired");
            }
            else
                SetBlocked("driver", name, "missing safe original start value; manual recovery required");
            return true;
        }
        return false;
    }
}
