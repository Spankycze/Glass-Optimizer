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

    private (bool Handled, DateTime Now, bool Enabled) PrepareThirdPartyTickCore(
        AiSystemRuntimeConfig config, bool canOptimizeNow, bool gameActive, bool allowInactiveAppObservation)
    {
        DateTime now = DateTime.UtcNow;
        bool enabled = config.Enabled && config.SelfOptimizationEnabled;
        // The user playing, the computer becoming busy or AI being switched
        // off breaks a continuous idle window IMMEDIATELY. Do not let the
        // ordinary 1-3 minute inventory throttle retain stale evidence.
        bool resetIdleObservation = RustNativeCore.TryThirdPartyShouldResetIdleObservation(
            enabled, canOptimizeNow, allowInactiveAppObservation, gameActive,
            out bool nativeReset)
            ? nativeReset
            : !enabled || (!canOptimizeNow && !allowInactiveAppObservation) || gameActive;
        if (resetIdleObservation)
        {
            _absentSince.Clear();
            _lastObservationUtc = default;
        }
        else if (_absentSince.Count != 0 || _owned.Count != 0)
        {
            // Only metadata is read on unchanged profiles. Skip the extra
            // check when nothing is being observed or recovered.
            ObserveFeatureProfile(UserFeatureProfileService.Load());
        }
        if (!_journalHealthy)
        {
            if (!AiThirdPartyIdlePolicy.MayRetryJournalRead(_lastJournalErrorUtc, now))
                return (true, now, enabled);
            if (RejectedJournalUnchanged()) return (true, now, enabled);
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
            return (true, now, enabled);
        if (!configurationChanged && _journalHealthy &&
            AiThirdPartyIdlePolicy.CanThrottleDisabledIdleTick(
                enabled, _owned.Count, _references.Count, _lastScanUtc, now) &&
            !ExternalJournalChangeDue(now))
            return (true, now, enabled);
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
                return (true, now, enabled);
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
                return (true, now, enabled);
            // User activity OR a new KEEP choice: the normal serialized
            // journal/inventory transaction below performs the restoration.
        }
        return (false, now, enabled);
    }

    private async Task<bool> ThirdPartyJournalPhaseAsync(DateTime now, bool enabled, AiSystemRuntimeConfig config)
    {
            Interlocked.Increment(ref _perfLeaseAcquired);
            long journalStarted = Stopwatch.GetTimestamp();
            try { ReloadJournalUnderLease(); }
            finally
            {
                RecordPhaseTicks(ref _perfJournalLoadTicks,
                    ref _perfJournalLoadMaxTicks,
                    Stopwatch.GetTimestamp() - journalStarted);
            }
            if (!_journalHealthy) return true;
            if (_learningRepairPending)
            {
                // Only auxiliary measurement data was damaged. Preserve ALL
                // validated owners; atomically repair learning while leased,
                // and DO NOT attempt any Windows mutation in this cycle.
                try
                {
                    await PersistAsync(CancellationToken.None).ConfigureAwait(false);
                    _learningRepairPending = false;
                    // Resume valid owner recovery on the NEXT normal host
                    // tick, not after a stale 1-3min or failed-off cooldown.
                    _lastScanUtc = DateTime.MinValue;
                    _lastFailedOffRestoreUtc = default;
                }
                catch (Exception ex)
                {
                    _journalHealthy = false;
                    _lastJournalErrorUtc = DateTime.UtcNow;
                    LogService.Error("ai-system", "AI journal learning repair failed", ex);
                }
                return true;
            }
            if (!enabled && _owned.Count == 0 && _references.Count == 0)
            {
                // This is a completed journal-only inventory; no native
                // startup or process work was required.
                _lastScanUtc = now;
                _lastAiEnabled = enabled;
                _lastServicesEnabled = config.ServicesEnabled;
                _lastTasksEnabled = config.ScheduledTasksEnabled;
                return true;
            }
        return false;
    }

    private (bool Handled, OwnedPresence OwnedPresence, bool MayObserveAny, UserFeatureProfile? Profile, bool TrustedPreferences) ThirdPartyGatesPhase(
        DateTime now, bool enabled, AiSystemRuntimeConfig config, bool canOptimizeNow, bool gameActive, bool allowInactiveAppObservation)
    {
            // AI-off still restores owned entries, but needs native startup
            // inventory only if one of our actual owners is a startup row.
            // Other shutdown recovery does not need a full process snapshot.
            OwnedPresence ownedPresence = CaptureOwnedPresence(_owned);
            bool mayIntroduceAtScan = AiThirdPartyIdlePolicy.MayIntroduceChange(
                enabled, canOptimizeNow, gameActive, _owned.Count,
                ownedPresence.HasService,
                _references.Count != 0);
            // Startup-only observation is permitted during normal
            // interactive desktop use when the target app itself is absent.
            // It NEVER allows service stops, Firefox task changes or a game
            // overlay interruption. Those still require whole-PC real idle.
            bool mayObserveUnusedStartup = AiThirdPartyIdlePolicy.MayIntroduceChange(
                enabled, allowInactiveAppObservation, gameActive, _owned.Count,
                ownedPresence.HasService, _references.Count != 0);
            bool mayObserveAny = mayIntroduceAtScan || mayObserveUnusedStartup;
            if (!mayObserveAny)
            {
                _absentSince.Clear();
                _lastObservationUtc = default;
            }
            else if (!mayIntroduceAtScan)
            {
            }
            // An unowned, reference-free AI has nothing to recover while
            // a game is active or the machine is not in a quiet window.
            // The journal was freshly validated above; no profile, registry
            // or process inventory is required in this path.
            if (AiThirdPartyIdlePolicy.CanSkipUnownedInventory(
                    enabled, mayObserveAny, true,
                    _owned.Count, _references.Count))
            {
                FinishUnownedNoActionScan(
                    now, enabled, config.ServicesEnabled, config.ScheduledTasksEnabled);
                return (true, ownedPresence, mayObserveAny, null, false);
            }
            // The preference snapshot is shared by all remaining decisions.
            UserFeatureProfile? profile = enabled
                ? UserFeatureProfileService.Load() : null;
            if (profile is not null)
                ObserveFeatureProfile(profile);
            bool trustedPreferences = profile is { IsUntrusted: false };
            if (AiThirdPartyIdlePolicy.CanSkipUnownedInventory(
                    enabled, mayObserveAny, trustedPreferences,
                    _owned.Count, _references.Count))
            {
                FinishUnownedNoActionScan(
                    now, enabled, config.ServicesEnabled, config.ScheduledTasksEnabled);
                return (true, ownedPresence, mayObserveAny, profile, trustedPreferences);
            }
        return (false, ownedPresence, mayObserveAny, profile, trustedPreferences);
    }
}

