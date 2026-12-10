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

    private async Task<(BackgroundActivityService.AiObservedSnapshot Observed, IReadOnlyList<StartupEntry> Startup, Func<string, bool> Activity)> ThirdPartyScansPhaseAsync(
        DateTime now, bool enabled, AiSystemRuntimeConfig config, bool canOptimizeNow, bool gameActive,
        CancellationToken token, AiSystemSmoothnessHealth? telemetry, OwnedPresence ownedPresence,
        bool mayObserveAny, UserFeatureProfile? profile, bool trustedPreferences)
    {
            bool needStartup = AiThirdPartyIdlePolicy.NeedsStartupInventory(
                mayObserveAny,
                ownedPresence.HasStartup,
                trustedPreferences);
            IReadOnlyList<StartupEntry> startup = Array.Empty<StartupEntry>();
            if (!needStartup)
                Interlocked.Increment(ref _perfStartupSkips);
            if (needStartup)
            {
                Interlocked.Increment(ref _perfStartupScans);
                long scanStarted = Stopwatch.GetTimestamp();
                try
                {
                    startup = await StartupManagerService.GetAiUserRunAsync(token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    RecordPhaseTicks(ref _perfStartupLoadTicks,
                        ref _perfStartupLoadMaxTicks,
                        Stopwatch.GetTimestamp() - scanStarted);
                }
            }
            IReadOnlyList<BackgroundActivityState> apps =
                Array.Empty<BackgroundActivityState>();
            if (enabled)
            {
                Interlocked.Increment(ref _perfAppScans);
                long scanStarted = Stopwatch.GetTimestamp();
                try
                {
                    apps = await BackgroundActivityService.ReadForAiAsync(
                        startup, profile!, token).ConfigureAwait(false);
                }
                finally
                {
                    RecordPhaseTicks(ref _perfAppLoadTicks,
                        ref _perfAppLoadMaxTicks,
                        Stopwatch.GetTimestamp() - scanStarted);
                }
            }
            // Do not grant 1/3-minute scan credit or swallow a config
            // transition until ALL native reads have succeeded. Transient
            // inventory errors must retry next FanAgent tick.
            _lastScanUtc = now;
            _lastAiEnabled = enabled;
            _lastServicesEnabled = config.ServicesEnabled;
            _lastTasksEnabled = config.ScheduledTasksEnabled;
            if (AiThirdPartyIdlePolicy.CanAccumulateIdleEvidence(
                    enabled, trustedPreferences))
            {
                if (!AiThirdPartyIdlePolicy.IsContinuousObservation(
                        _lastObservationUtc, now))
                    _absentSince.Clear();
                _lastObservationUtc = now;
            }
            else
            {
                // No trusted preferences means no admissible idle evidence.
                // Discard historical credits so a future repaired profile
                // must observe a fresh quiet period before any new change.
                _absentSince.Clear();
                _lastObservationUtc = default;
            }
            // Fixed AI inventory order has a prebuilt static key index.
            // This value-type view avoids the second per-scan Dictionary
            // allocation while retaining fast, identity-checked lookup.
            var observed = new BackgroundActivityService.AiObservedSnapshot(apps);
            await AdvancePassiveReferenceAsync(now,
                AiThirdPartyIdlePolicy.MayObserveReference(
                    enabled, config.ServicesEnabled, trustedPreferences),
                canOptimizeNow && !gameActive,
                telemetry, token).ConfigureAwait(false);
            bool Activity(string app) =>
                !observed.TryGetValue(app, out var state) ||
                AiThirdPartyIdlePolicy.OwnedPresenceRequiresRestore(
                    true, state.ProcessCount > 0);
        return (observed, startup, Activity);
    }

    private async Task<bool> ThirdPartyRecoveryPhaseAsync(
        DateTime now, bool enabled, AiSystemRuntimeConfig config, bool canOptimizeNow, bool gameActive,
        CancellationToken token, AiSystemSmoothnessHealth? telemetry, bool trustedPreferences,
        UserFeatureProfile? profile, Func<string, bool> activity)
    {
            // Always restore before discovering anything new. An owned entry
            // remains in the journal if the original state cannot be restored.
            bool restoreAttempted = false;
            for (int recoveryPhase = 0; recoveryPhase < 3; recoveryPhase++)
            foreach (Owner owner in _owned.Values)
            {
                var (ownerStop, ownerAttempted) = await ThirdPartyRecoveryOwnerPhaseAsync(owner, recoveryPhase, now, enabled, config, canOptimizeNow, gameActive, token, telemetry, trustedPreferences, profile, activity);
                restoreAttempted |= ownerAttempted;
                if (ownerStop) return true;
            }
            if (restoreAttempted)
            {
                if (!enabled)
                    _lastFailedOffRestoreUtc = now;
                return true; // Never apply while recovery failed.
            }
        return false;
    }
}

