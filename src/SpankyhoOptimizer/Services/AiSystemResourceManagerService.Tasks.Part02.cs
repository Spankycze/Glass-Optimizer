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
    private async Task RestoreAllAsync(CancellationToken token, bool includePerformanceTrials = true)
    {
        if (includePerformanceTrials)
            await _tweakRuntime.RestoreAllAsync(token).ConfigureAwait(false);
        await _securityRuntime.RestoreAllAsync(token).ConfigureAwait(false);
        await AdaptivePowerRuntimeService.RestoreAllAiSettingsAsync(token).ConfigureAwait(false);
        await RestoreKindAsync("service", token).ConfigureAwait(false);
        await RestoreKindAsync("task", token).ConfigureAwait(false);
        await RestoreKindAsync("driver", token).ConfigureAwait(false);
        _lastAction = "restore all";
    }

    private async Task RestoreKindAsync(string kind, CancellationToken token)
    {
        IReadOnlyList<KeyValuePair<string, AiSystemRuntimeItemState>> owned =
            AiPendingTrialSelectionPolicy.SnapshotManagedKind(_items, kind);
        for (int index = 0; index < owned.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var pair = owned[index];
            var state = pair.Value;
            try
            {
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
                        continue;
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
                        continue;
                    }

                    TaskRuntimeState current = TaskSchedulerComService.GetRuntimeState(state.Id, token);
                    if (current.Enabled)
                    {
                        _items[pair.Key] = AiMaintenanceOwnershipPolicy.Relinquish(state,
                            DateTime.UtcNow, "task already enabled outside AI", TimeSpan.FromHours(12));
                        continue;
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
                        continue;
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
                        continue;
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
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // A cancelled restore is incomplete, never an implicit
                // success. The enclosing user action persists partial
                // progress in its finally block before reporting failure.
                throw;
            }
            catch (Exception ex)
            {
                _lastError = ex.GetBaseException().Message;
                LogService.Error("ai-system",
                    $"Restore {kind}/{state.Id} failed; ownership retained", ex);
            }
        }
    }

    // Every path that may re-enable a previously AI-owned service (manual
    // Restore all, crash recovery, A/B/A rollback and Reference A) must check
    // CURRENT image and ServiceDll provenance, not the cached candidate gate.
    // If provenance changed, keep the durable journal for manual recovery.
    private void RequireFreshServiceIdentityForRestore(AiSystemRuntimeItemState state)
    {
        if (IsWindowsOwnedServiceEntry(state.Id, requireFresh: true)) return;
        const string reason = "obnova blokována: změněná/neověřená cesta služby nebo ServiceDll; ruční obnova nutná, AI záznam zachován";
        SetBlocked("service", state.Id, reason);
        throw new InvalidOperationException(reason);
    }

    internal static bool CanRestoreDriverProvenance(
        bool installed, bool windowsOwned, int type, int snapshotStart, int liveStart) =>
        installed && windowsOwned &&
        AiDriverAutomationPolicy.IsEligibleDriverType(type) &&
        snapshotStart == liveStart && liveStart == 4;

    private async Task RestoreServiceAsync(
        AiSystemRuntimeItemState state,
        ServiceController controller,
        string reason,
        CancellationToken token,
        bool externallyNeeded = true)
    {
        // A stop/restart rollback must never launch a now-untrusted image.
        RequireFreshServiceIdentityForRestore(state);
        // Final readback even on recovery paths: a concurrent manual or OS
        // Start-type override must never be reverted by an old AI journal.
        int liveStart = ReadServiceStartType(state.Id);
        string restoreMode = AiVerifiedServiceHoldPolicy.WakeupDecision(
            state.OriginalServiceStart, liveStart);
        if (restoreMode == "external")
            throw new InvalidOperationException(
                "service start mode no longer owned by AI during restore");
        if (AiVerifiedServiceHoldPolicy.RequiresRestoreStartWrite(
                state.OriginalServiceStart, liveStart))
            WriteServiceStartType(state.Id, state.OriginalServiceStart!.Value);

        controller.Refresh();
        if (state.WasRunningBefore && controller.Status == ServiceControllerStatus.Stopped)
        {
            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
        }

        // RestoreAll, service wakeup and crash recovery ALL use this method.
        // A successful SCM command is not proof that Windows retained the
        // original Start mode or that a previously running service restarted.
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

    internal static bool IsCriticalService(string name)
    {
        // The list below a service identity decides whether the resource
        // manager may touch it at all, so the core answers it where it can read
        // the name as ASCII; the managed rule stays in charge for every name it
        // declines, including a non-ASCII one, which takes a different managed
        // branch than the one the core reproduces.
        if (RustNativeCore.TryReadAiServiceIsCritical(name, out bool native)) return native;
        if (CriticalServiceDenylist.Contains(name)) return true;
        // Windows service identities are normally ASCII. Compare the
        // denylist fragments without allocating a lowercase copy or LINQ
        // predicate on every candidate admission check. Preserve exact
        // legacy invariant-lowercase semantics for non-ASCII imports.
        if (name.AsSpan().IndexOfAnyExceptInRange('\0', '\x7f') < 0)
        {
            foreach (string fragment in CriticalServiceFragments)
                if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
        string lower = name.ToLowerInvariant();
        return CriticalServiceFragments.Any(lower.Contains);
    }
}
