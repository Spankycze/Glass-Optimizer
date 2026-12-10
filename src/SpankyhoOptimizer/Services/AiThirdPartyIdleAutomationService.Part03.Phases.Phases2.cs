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

    private (bool Handled, OwnedPresence OwnedPresence, bool MayObserveAny, UserFeatureProfile? Profile, bool TrustedPreferences) ThirdPartyGatesPhasePhase(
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

