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

    private static RustNativeCore.AiDriverDispositionInputNative BuildDriverDispositionInput(
        AiSystemRuntimeItemState state, DriverRegistrySnapshot driver,
        int start, bool quietEnough)
    {
        return new RustNativeCore.AiDriverDispositionInputNative
        {
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            Installed = (byte)(driver.Installed ? 1 : 0),
            WindowsOwned = (byte)(driver.WindowsOwned ? 1 : 0),
            TypeEligible = (byte)(AiDriverAutomationPolicy.IsEligibleDriverType(driver.Type) ? 1 : 0),
            AttachedDevice = (byte)(driver.AttachedDevice ? 1 : 0),
            ShouldReleaseHold = (byte)(state.Managed && state.Sleeping && start == 4 && !driver.AttachedDevice && AiDriverAutomationPolicy.ShouldRelease(state, DateTime.UtcNow) ? 1 : 0),
            OriginalIsDemand = (byte)(state.OriginalServiceStart is int origStart && origStart == 3 ? 1 : 0),
            CanRestoreAttached = (byte)(state.Managed && state.Sleeping && start == 4 && driver.AttachedDevice && AiDriverAutomationPolicy.CanRestoreAttachedDevice(state, start, true) ? 1 : 0),
            QuietEnough = (byte)(quietEnough ? 1 : 0),
            StartTypeEligible = (byte)(AiDriverAutomationPolicy.IsEligibleStartType(start) ? 1 : 0),
            StartType = start
        };
    }

    private bool TryHandleDriverDisposition(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver, bool quietEnough)
    {
        RustNativeCore.AiDriverDispositionInputNative dispInput =
            BuildDriverDispositionInput(state, driver, start, quietEnough);
        if (!RustNativeCore.TryClassifyDriverDisposition(in dispInput, out int disposition))
            return HandleDriverFallbackChain(name, state, start, driver, quietEnough);
        switch (disposition)
        {
            case RustNativeCore.DriverDispBlockNotInstalled:
                SetBlocked("driver", name, "not installed");
                return true;
            case RustNativeCore.DriverDispBlockUntrustedOwned:
                SetBlocked("driver", name, "cesta spravovaného ovladače se změnila; ruční obnova nutná, AI záznam zachován");
                return true;
            case RustNativeCore.DriverDispBlockUntrustedUnowned:
                SetBlocked("driver", name, "není potvrzený Windows/System32 driver");
                return true;
            case RustNativeCore.DriverDispBlockIneligibleType:
                SetBlocked("driver", name, "jen volitelné kernel ovladače (Type=1)");
                return true;
            case RustNativeCore.DriverDispBlockUnknownStartRetain:
                SetBlocked("driver", name, "driver Start unreadable; retain original AI disable ownership");
                return true;
            case RustNativeCore.DriverDispRestoreHoldExpired:
            {
                int original = state.OriginalServiceStart!.Value;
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
                return true;
            }
            case RustNativeCore.DriverDispBlockHoldMissingOriginal:
                SetBlocked("driver", name, "missing safe original start value; manual recovery required");
                return true;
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
            case RustNativeCore.DriverDispRelinquishExternalRestore:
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
            case RustNativeCore.DriverDispResetObservation:
                ResetObservation("driver", name);
                return true;
            case RustNativeCore.DriverDispBlockIneligibleStart:
                SetBlocked("driver", name, AiDriverAutomationPolicy.IneligibleReason(start));
                return true;
            case RustNativeCore.DriverDispBlockAttachedActive:
                SetBlocked("driver", name, "připojené zařízení / driver je aktivně používaný");
                return true;
        }
        return false;
    }
}
