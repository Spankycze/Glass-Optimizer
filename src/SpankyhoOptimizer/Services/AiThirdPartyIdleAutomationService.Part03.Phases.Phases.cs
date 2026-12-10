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

    private bool PrepareThirdPartyTickGatePhase(DateTime now, bool enabled, AiSystemRuntimeConfig config)
    {
        if (!_journalHealthy)
        {
            if (!AiThirdPartyIdlePolicy.MayRetryJournalRead(_lastJournalErrorUtc, now))
            return true;
            if (RejectedJournalUnchanged()) return true;
        }
        // Changes to global AI/service/task switches must not be delayed
        // by the normal 3-minute idle inventory throttle.
        bool configurationChanged =
            _lastAiEnabled != enabled ||
            _lastServicesEnabled != config.ServicesEnabled ||
            _lastTasksEnabled != config.ScheduledTasksEnabled;
        // AI disabled with no owned changes: lightweight bounded periodic
        // shared-journal refresh, not expensive Windows inventory every 5s.
        if (!configurationChanged && _journalHealthy &&
            AiThirdPartyIdlePolicy.IsFailedOffRestoreCoolingDown(
                enabled, _owned.Count, _lastFailedOffRestoreUtc, now) &&
            !ExternalJournalChangeDue(now))
            return true;
        if (!configurationChanged && _journalHealthy &&
            AiThirdPartyIdlePolicy.CanThrottleDisabledIdleTick(
                enabled, _owned.Count, _references.Count, _lastScanUtc, now) &&
            !ExternalJournalChangeDue(now))
            return true;
        // Continue owned recovery promptly, but native inventory only once
        // per minute during otherwise unchanged FanAgent 5-second cycles.
        bool withinActiveScanCooldown = RustNativeCore.TryThirdPartyIsWithinActiveScanCooldown(
            configurationChanged, _journalHealthy, enabled, _owned.Count, _lastScanUtc, now,
            out bool nativeCooldown)
            ? nativeCooldown
            : !configurationChanged && _journalHealthy && enabled &&
              now - _lastScanUtc < (_owned.Count > 0
                  ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(3));
        if (withinActiveScanCooldown && !ExternalJournalChangeDue(now))
        {
            if (!AiThirdPartyIdlePolicy.IsOwnedRecoveryProbeDue(
                    _owned.Count, _lastUrgentProbeUtc, now))
            return true;
            _lastUrgentProbeUtc = now;
            bool recoveryRequested = AnyOwnedAppReopened(
                _owned, BackgroundActivityService.IsRunningForAi);
            if (!recoveryRequested)
            {
                // Saving a "Ponechat" preference must restore already
                // AI-owned startup/task/service resources promptly, even
                // when the app has not been launched yet. Load() reuses its
                // synchronized in-memory snapshot after a verified Save().
                UserFeatureProfile currentPreferences = UserFeatureProfileService.Load();
                if (currentPreferences.IsUntrusted)
                {
                    // Lost/corrupt consent is not permission to keep a
                    // previously disabled service/task until minute-long
                    // inventory cooldown expires. Restore owned state now.
                    recoveryRequested = true;
                }
                else
                {
                    recoveryRequested = AnyOwnedAppReopened(_owned,
                        app => currentPreferences.Keeps("bg:" + app + ":keep"));
                }
            }
            if (!recoveryRequested)
            return true;
            // User activity OR a new KEEP choice: the normal serialized
            // journal/inventory transaction below performs the restoration.
        }
        return false;
    }
}

