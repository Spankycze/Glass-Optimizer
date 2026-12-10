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

    private async Task<(bool Stop, bool Attempted)> ThirdPartyRecoveryOwnerPhaseAsync(
        Owner owner, int recoveryPhase, DateTime now, bool enabled, AiSystemRuntimeConfig config, bool canOptimizeNow, bool gameActive,
        CancellationToken token, AiSystemSmoothnessHealth? telemetry, bool trustedPreferences,
        UserFeatureProfile? profile, Func<string, bool> activity)
    {
        bool restoreAttempted = false;
            if (RecoveryPriority(owner.Kind) != recoveryPhase) return (false, false);
                token.ThrowIfCancellationRequested();
                bool externallyRestored = await WasExternallyRestoredAsync(owner, token)
                    .ConfigureAwait(false);
                bool withinHold = AiThirdPartyIdlePolicy.MayKeepOwnedHold(
                    owner.Kind, enabled, config.ServicesEnabled,
                    config.ScheduledTasksEnabled, owner.AppliedUtc, now);
                // The shared inventory can be older than a just-relaunched
                // app. While a managed change is still being held, make a
                // narrow native presence check before deciding to keep it.
                // The urgent 10-second probe may have detected the reopen
                // after the shared inventory was sampled.
                bool appActive = activity(owner.AppKey) ||
                    (withinHold && BackgroundActivityService.IsRunningForAi(owner.AppKey));
                bool userKeepsApp = trustedPreferences &&
                    profile!.Keeps("bg:" + owner.AppKey + ":keep");
                bool noGainRollback = enabled && owner.Kind == "service" &&
                    config.ServicesEnabled && !userKeepsApp &&
                    !externallyRestored && !appActive &&
                    await UpdateServiceFeedbackAsync(owner, telemetry, now,
                        canOptimizeNow && !gameActive, token)
                        .ConfigureAwait(false);
                bool keepOwnedEntry = RustNativeCore.TryThirdPartyShouldKeepOwnedEntry(
                    withinHold, trustedPreferences, noGainRollback, owner.Pending,
                    appActive, userKeepsApp, externallyRestored, out bool nativeKeep)
                    ? nativeKeep
                    : withinHold && trustedPreferences &&
                      !noGainRollback && !owner.Pending && !appActive &&
                      !userKeepsApp && !externallyRestored;
                if (keepOwnedEntry)
                    return (false, restoreAttempted);
                // Only a natural hold expiry, not user activity/AI-off/no
                // benefit, permits collecting restored reference A2. No
                // extra Windows service toggle is made for this experiment.
                bool priorPositiveTrend = _feedback.TryGetValue(Key(owner.Kind, owner.Id), out var prior) &&
                    prior.Verdict == "positive-system-trend";
                bool passiveReference = RustNativeCore.TryThirdPartyAllowPassiveReference(
                    new RustNativeCore.ThirdPartyPassiveReferenceNativeInput
                    {
                        Enabled = (byte)(enabled ? 1 : 0),
                        ServicesEnabled = (byte)(config.ServicesEnabled ? 1 : 0),
                        TrustedPreferences = (byte)(trustedPreferences ? 1 : 0),
                        UserKeepsApp = (byte)(userKeepsApp ? 1 : 0),
                        NoGainRollback = (byte)(noGainRollback ? 1 : 0),
                        AppActive = (byte)(appActive ? 1 : 0),
                        CanOptimizeNow = (byte)(canOptimizeNow ? 1 : 0),
                        GameActive = (byte)(gameActive ? 1 : 0),
                        OwnerIsService = (byte)(owner.Kind == "service" ? 1 : 0),
                        OwnerPending = (byte)(owner.Pending ? 1 : 0),
                        AppliedUtcKind = (byte)owner.AppliedUtc.Kind,
                        ExternallyRestored = (byte)(externallyRestored ? 1 : 0),
                        PriorPositiveTrend = (byte)(priorPositiveTrend ? 1 : 0),
                        HasBaselineCpu = (byte)(owner.BaselineCpuPercent.HasValue ? 1 : 0),
                        HasBaselineRam = (byte)(owner.BaselineRamMiB.HasValue ? 1 : 0),
                        FeedbackSamples = owner.FeedbackSamples,
                        AppliedUtcTicks = owner.AppliedUtc.Ticks,
                        NowUtcTicks = now.Ticks,
                    },
                    out bool nativePassiveRef)
                    ? nativePassiveRef
                    : enabled && config.ServicesEnabled &&
                      trustedPreferences && !userKeepsApp && !noGainRollback &&
                      !appActive &&
                      canOptimizeNow && !gameActive && owner.Kind == "service" &&
                      !owner.Pending && owner.AppliedUtc.Kind == DateTimeKind.Utc &&
                      owner.AppliedUtc <= now &&
                      now - owner.AppliedUtc >= TimeSpan.FromHours(6) &&
                      !externallyRestored &&
                      priorPositiveTrend &&
                      owner.BaselineCpuPercent.HasValue && owner.BaselineRamMiB.HasValue &&
                      owner.FeedbackSamples == 3;
                restoreAttempted = true;
                if (await RestoreAsync(owner, token).ConfigureAwait(false))
                {
                    if (passiveReference)
                    {
                        string id = Key(owner.Kind, owner.Id);
                        _references[id] = new ReferenceTrial(owner.Id, owner.AppKey, now,
                            owner.BaselineCpuPercent!.Value, owner.BaselineRamMiB!.Value,
                            owner.SumCpuPercent / 3, owner.SumRamMiB / 3);
                        LogService.Info("ai-system",
                            $"AI_APP_IDLE_ABA_REFERENCE_START app={owner.AppKey} " +
                            "afterNaturalRestore=true causalProof=false");
                    }
                    _owned.Remove(Key(owner.Kind, owner.Id));
                    _absentSince.Remove(owner.AppKey);
                    _externallyOverriddenUntil[owner.AppKey] = now.AddMinutes(30);
                    await PersistAsync(token).ConfigureAwait(false);
                    string restoreReason = RustNativeCore.TryThirdPartyClassifyRestoreReason(
                        userKeepsApp, noGainRollback, appActive, externallyRestored,
                        out string nativeRestoreReason)
                        ? nativeRestoreReason
                        : (userKeepsApp ? "user-keeps-app" :
                           noGainRollback ? "no-measurable-resource-trend" :
                           appActive ? "app-in-use" :
                           externallyRestored ? "external-native-override" :
                           "AI-off-or-hold-expired");
                    LogService.Info("ai-system",
                        $"AI_APP_IDLE_RESTORE kind={owner.Kind} app={owner.AppKey} reason={restoreReason}");
                    _lastFailedOffRestoreUtc = default;
                    // Restore only one completed resource per tick.
                return (true, true);
                }
                // A missing or externally modified entry cannot starve
                // later independently owned resources.
        return (false, restoreAttempted);
    }
}

