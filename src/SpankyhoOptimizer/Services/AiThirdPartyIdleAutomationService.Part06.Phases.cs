using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private async Task<bool> RestoreAsyncPhase(Owner owner, CancellationToken token)
    {
        try
        {
            if (owner.Kind == "startup")
            {
                // The shared tick inventory can already be minutes old. Even
                // a DISABLED row may have been enabled, removed or repointed
                // while other asynchronous recovery work was running. Always
                // use fresh native HKCU Run evidence before confirming success
                // OR issuing a restorative write to this exact owned entry.
                IReadOnlyList<StartupEntry> latest = await StartupManagerService
                    .GetAiUserRunAsync(token).ConfigureAwait(false);
                if (IsStartupRestoreConfirmed(owner, latest,
                        requireNativeAdmission: true))
                    return true; // Verified existing user restoration.
                if (IsExternallyResolvedStartupWithoutDisabledSlot(owner, latest,
                        requireNativeAdmission: true))
                {
                    // The user replaced the Run command and the AI-owned
                    // disabled slot no longer exists. Nothing remains for AI
                    // to restore; relinquish ownership without ANY Windows
                    // write. A surviving disabled twin always blocks release.
                    LogService.Info("ai-system",
                        $"AI_APP_IDLE_EXTERNAL_STARTUP_RESOLVED app={owner.AppKey} " +
                        "disabledSlotAbsent=true windowsWrites=0");
                    return true;
                }
                StartupEntry? current = FindAdmissibleOwnedRestore(
                    owner, latest, requireNativeAdmission: true);
                if (current is null) return false;
                await StartupManagerService.SetEnabledAsync(current, true, token)
                    .ConfigureAwait(false);
                // Do not discard durable ownership until the actual HKCU
                // Run entry is observed enabled again. SetEnabledAsync may
                // complete despite a later native readback contradiction.
                var confirmed = await StartupManagerService
                    .GetAiUserRunAsync(token).ConfigureAwait(false);
                return IsStartupRestoreConfirmed(owner, confirmed,
                    requireNativeAdmission: true);
            }
            if (owner.Kind == "service")
            {
                using var service = new ServiceController(owner.Id);
                if (service.Status == ServiceControllerStatus.Running) return true;
                if (!AiThirdPartyIdlePolicy.MayRestoreServiceStart(
                        owner.OriginallyRunning, service.Status,
                        (int)service.StartType, owner.OriginalServiceStartMode))
                    return false;
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running,
                    TimeSpan.FromSeconds(8));
                return service.Status == ServiceControllerStatus.Running;
            }
            // Task ownership is no longer part of the AI third-party idle
            // automation contract. Generic startup editing remains separate.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Manual cancellation cannot be treated as an ordinary blocked
            // candidate. The owned journal remains durable and the caller
            // must report that restoration was interrupted.
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system",
                $"AI app idle restore blocked kind={owner.Kind} id={owner.Id}", ex);
        }
        return false;
    }
}

