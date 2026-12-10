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

    private bool HandleDriverFallbackGuardsPhase(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver)
    {
        if (!driver.Installed)
        {
            SetBlocked("driver", name, "not installed");
            return true;
        }
        if (!driver.WindowsOwned)
        {
            SetBlocked("driver", name, state.Managed && state.Sleeping
                ? "cesta spravovaného ovladače se změnila; ruční obnova nutná, AI záznam zachován"
                : "není potvrzený Windows/System32 driver");
            return true;
        }
        if (!AiDriverAutomationPolicy.IsEligibleDriverType(driver.Type))
        {
            SetBlocked("driver", name, "jen volitelné kernel ovladače (Type=1)");
            return true;
        }
        if (state.Managed && state.Sleeping &&
            AiMaintenanceServiceStartPolicy.MustRetainOwnerOnUnknownStart(start))
        {
            SetBlocked("driver", name,
                "driver Start unreadable; retain original AI disable ownership");
            return true;
        }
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

    private bool HandleDriverFallbackAttachedPhase(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver)
    {
        if (state.Managed && state.Sleeping && start == 4 && driver.AttachedDevice)
        {
            if (!AiDriverAutomationPolicy.CanRestoreAttachedDevice(state, start, true))
            {
                SetBlocked("driver", name,
                    "device attached but original driver start mode unknown; manual recovery required");
                return true;
            }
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

    private bool HandleDriverFallbackQuietPhase(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver, bool quietEnough)
    {
        if (!quietEnough || start == 4)
        {
            ResetObservation("driver", name);
            return true;
        }
        if (!AiDriverAutomationPolicy.IsEligibleStartType(start))
        {
            SetBlocked("driver", name, AiDriverAutomationPolicy.IneligibleReason(start));
            return true;
        }
        if (driver.AttachedDevice)
        {
            SetBlocked("driver", name, "připojené zařízení / driver je aktivně používaný");
            return true;
        }
        return false;
    }
}

