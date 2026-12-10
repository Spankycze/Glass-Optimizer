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

    private async Task RestoreKindItemPhaseAsync(string kind, KeyValuePair<string, AiSystemRuntimeItemState> pair, CancellationToken token)
    {
        var state = pair.Value;
                if (kind == "service")
                {
                    int liveStart = ReadServiceStartType(state.Id);
                    if (!AiMaintenanceOwnershipPolicy.ServiceStartStillOwned(
                            state.OriginalServiceStart, liveStart, state.VerificationPhase))
                    {
                        _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                            DateTime.UtcNow, "external service start mode preserved during restore",
                            TimeSpan.FromHours(12));
                        AppendAction("service", state.Id, "external override", "restore all yielded");
                        return;
                    }

                    using var controller = new ServiceController(state.Id);
                    await RestoreServiceAsync(state, controller, "restore all", token,
                        externallyNeeded: false).ConfigureAwait(false);
                }
                else if (kind == "task")
                {
                    if (state.OriginalTaskEnabled != true)
                    {
                        _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                            DateTime.UtcNow, "task original enabled state not AI-owned",
                            TimeSpan.FromHours(12));
                        return;
                    }

                    TaskRuntimeState current = TaskSchedulerComService.GetRuntimeState(state.Id, token);
                    if (current.Enabled)
                    {
                        _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                            DateTime.UtcNow, "task already enabled outside AI", TimeSpan.FromHours(12));
                        return;
                    }

                    TaskSchedulerComService.SetEnabled(state.Id, true, token);
                    if (!TaskSchedulerComService.GetRuntimeState(state.Id, token).Enabled)
                        throw new InvalidOperationException("AI task restore readback did not confirm enabled.");

                    _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                        DateTime.UtcNow, "restored by AI", TimeSpan.FromMinutes(10));
                    _restoredCount++;
                    AppendAction("task", state.Id, "restored", "restore all");
                }
                else if (kind == "driver")
                {
                    int liveStart = ReadServiceStartType(state.Id);
                    if (!AiMaintenanceOwnershipPolicy.DriverStartStillOwned(
                            state.OriginalServiceStart, liveStart))
                    {
                        string reason = AiMaintenanceOwnershipPolicy.DriverAlreadyRestored(
                            state.OriginalServiceStart, liveStart)
                            ? "driver already restored outside AI"
                            : "external driver start mode preserved during restore";
                        _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                            DateTime.UtcNow, reason, TimeSpan.FromHours(12));
                        AppendAction("driver", state.Id, "external override", reason);
                        return;
                    }

                    // Restore all runs outside the candidate observation loop;
                    // ownership of Start=4 alone does not prove this is still
                    // the SAME optional Windows driver that AI disabled.
                    DriverRegistrySnapshot restoreDriver = ReadDriverRegistrySnapshot(state.Id);
                    if (!CanRestoreDriverProvenance(
                            restoreDriver.Installed, restoreDriver.WindowsOwned,
                            restoreDriver.Type, restoreDriver.Start, liveStart))
                    {
                        SetBlocked("driver", state.Id,
                            "obnova ovladače blokována: identita se změnila; ruční kontrola nutná, AI záznam zachován");
                        return;
                    }
                    WriteServiceStartType(state.Id, state.OriginalServiceStart!.Value);
                    int confirmedStart = ReadServiceStartType(state.Id);
                    if (AiMaintenanceWriteAheadPolicy.DriverRestoreReadbackReason(
                            state.OriginalServiceStart, confirmedStart) is string driverFailure)
                        throw new InvalidOperationException(
                            "restore all driver readback: " + driverFailure);
                    _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                        DateTime.UtcNow, "driver start restored", TimeSpan.FromMinutes(10));
                    _restoredCount++;
                    AppendAction("driver", state.Id, "restored", "restore all");
                }
    }
}

