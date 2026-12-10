using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private async Task<(bool SchemeMayHaveChanged, bool TransitionBoostKnown, int TransitionBoost)> TickTransitionPhaseAsync(CancellationToken token, ProcessLoadSample processSample, double load, double rawLoad, RuntimeMode desired, string? tunerGuid, bool tunerEppKnown, int actualTunerEpp, bool schemeMayHaveChanged, bool transitionBoostKnown, int transitionBoost, int learnedEpp, bool shouldEnterTransition, bool modeChangingGate, AdaptiveRampTargets ramp)
    {
        var applied = await TickTransitionApplyPhaseAsync(token, processSample, load, rawLoad, desired, tunerGuid, tunerEppKnown, actualTunerEpp, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, learnedEpp, shouldEnterTransition, modeChangingGate, ramp);
        if (shouldEnterTransition)
            TickTransitionCommitPhase(desired, applied.ActiveGuid, applied.TargetEppConfirmed, applied.NativeTransitionVerified);
        return (applied.SchemeMayHaveChanged, applied.TransitionBoostKnown, applied.TransitionBoost);
    }

    private async Task<(bool SchemeMayHaveChanged, bool TransitionBoostKnown, int TransitionBoost, bool TargetEppConfirmed, bool NativeTransitionVerified, string ActiveGuid)> TickTransitionApplyPhaseAsync(CancellationToken token, ProcessLoadSample processSample, double load, double rawLoad, RuntimeMode desired, string? tunerGuid, bool tunerEppKnown, int actualTunerEpp, bool schemeMayHaveChanged, bool transitionBoostKnown, int transitionBoost, int learnedEpp, bool shouldEnterTransition, bool modeChangingGate, AdaptiveRampTargets ramp)
    {
    if (shouldEnterTransition)
    {
        bool nativeTransitionVerified = false;
        string activeGuid = tunerGuid!;
        var values = GetModeValues(desired);
        if (desired == RuntimeMode.Balanced)
            values = (learnedEpp, values.Boost);
        // Check both values independently; a missing EPP key must not
        // prevent a readable Boost key from being repaired.
        // The EPP register was already read earlier in this same tick for
        // learning. Reuse that exact native snapshot instead of opening
        // the registry key twice. MutateAiSettingAsync still re-reads the
        // current value and the active plan immediately before any write.
        bool eppKnown = tunerEppKnown;
        int currentEpp = actualTunerEpp;
        bool targetEppConfirmed = eppKnown && currentEpp == values.Epp;
        bool boostKnown = TryReadAcSetting(activeGuid, BoostSetting, out int currentBoost);
        transitionBoostKnown = boostKnown;
        transitionBoost = currentBoost;
        bool modeChanging = modeChangingGate;
        bool needsOwnershipCheck = RustNativeCore.TryAdaptivePowerNeedsOwnershipCheck(
            eppKnown, currentEpp, values.Epp, boostKnown, currentBoost, values.Boost, modeChanging,
            out bool nativeOwnershipNeeded)
            ? nativeOwnershipNeeded
            : (eppKnown && currentEpp != values.Epp) ||
              (boostKnown && currentBoost != values.Boost) ||
              modeChanging;
        if (needsOwnershipCheck)
        {
            // User-selected AI power management owns EPP autonomously.
            // A stale Suppressed flag must not disable its learned/dynamic
            // target. Other power settings (Boost, base settings) continue
            // to respect independently saved manual overrides.
            var ownership = await LoadAiPowerAsync(token).ConfigureAwait(false);
            bool suppressBoost = ownership.TryGetValue(OwnershipKey(activeGuid, BoostSetting), out var boostRow) &&
                boostRow.Suppressed;
            bool eppOrBoostDue = ShouldAttemptPowerMutation(eppKnown, currentEpp, values.Epp,
                aiEppControlEnabled: true, boostKnown, currentBoost, values.Boost, suppressBoost);
            if ((eppOrBoostDue || modeChanging) &&
                TryGetActiveSpankyScheme(out string? confirmedGuid) &&
                string.Equals(confirmedGuid, activeGuid, StringComparison.OrdinalIgnoreCase))
            {
                // Even a failed transaction may have touched a power
                // value before rollback; never reuse its old readback.
                schemeMayHaveChanged = true;
                bool applied = await ApplyAsync(
                    activeGuid, values.Epp, values.Boost, ramp, token)
                    .ConfigureAwait(false);
                bool actualEppReadable = false;
                int appliedEpp = -1;
                int appliedBoost = -1;
                if (applied)
                {
                    // Report actual verified values, not an intended value
                    // when the other setting has a manual-override guard.
                    actualEppReadable = TryReadAcSetting(activeGuid, EppSetting, out appliedEpp);
                    bool boostReadable = TryReadAcSetting(activeGuid, BoostSetting, out appliedBoost);
                    // Nula je platná hodnota boostu, ne selhání čtení. S
                    // neznámou se značí -1, shodný sentinel jako u EPP níže.
                    if (!boostReadable) appliedBoost = -1;
                }
                if (RustNativeCore.TryAdaptivePowerClassifyApplyReadback(
                        applied, eppOrBoostDue, modeChanging, targetEppConfirmed,
                        actualEppReadable, appliedEpp, values.Epp,
                        out bool nativeConfirmed, out bool nativeVerified))
                {
                    targetEppConfirmed = nativeConfirmed;
                    nativeTransitionVerified = nativeVerified;
                }
                else if (applied)
                {
                    targetEppConfirmed = actualEppReadable && appliedEpp == values.Epp;
                    nativeTransitionVerified = modeChanging && targetEppConfirmed;
                }
                else if (eppOrBoostDue)
                {
                    // EPP/Boost mismatch remained unapplied (e.g., plan switch or guard).
                    targetEppConfirmed = false;
                }
                if (applied)
                {
                    LogService.Info(
                        "power",
                        $"ADAPTIVE_POWER mode={desired} load={load:0.0}% raw={rawLoad:0.0}% game={processSample.GameActive} epp={appliedEpp} boost={appliedBoost} inc={ramp.IncThreshold} check={ramp.PerfCheckMs} dec={ramp.DecTime} coreMin={ramp.CoreMin} blocker={_lastBlocker}");
                }
            }
        }
            return (schemeMayHaveChanged, transitionBoostKnown, transitionBoost, targetEppConfirmed, nativeTransitionVerified, activeGuid);
        }
        return (schemeMayHaveChanged, transitionBoostKnown, transitionBoost, false, false, string.Empty);
    }

    private void TickTransitionCommitPhase(RuntimeMode desired, string activeGuid, bool targetEppConfirmed, bool nativeTransitionVerified)
    {
        bool modeChanged = desired != _mode;
        // Don't record a hypothetical transition after a failed native
        // write or plan switch. Otherwise future hysteresis/Idle exits
        // and the UI would use a mode Windows never confirmed.
        bool samePlan = !modeChanged ||
            (TryGetActiveSpankyScheme(out string? livePlan) &&
             string.Equals(livePlan, activeGuid, StringComparison.OrdinalIgnoreCase));
        if (CanCommitObservedMode(modeChanged, targetEppConfirmed, samePlan))
        {
            if (modeChanged)
            {
                DateTime transitionedUtc = DateTime.UtcNow;
                if (_mode == RuntimeMode.Idle && desired != RuntimeMode.Idle)
                    _lastIdleExitUtc = transitionedUtc;
                _lastModeTransitionUtc = transitionedUtc;
                _lastModeTransitionStamp = Stopwatch.GetTimestamp();
                if (nativeTransitionVerified)
                    _verifiedPowerSettingTransitions++;
            }
            _mode = desired;
        }
        _lastApplyStamp = Stopwatch.GetTimestamp();
    }

    private async Task<bool> TickHealPhaseAsync(CancellationToken token, bool powerManaged, bool tunerPlanActive, string? tunerGuid, AdaptiveRampTargets ramp, bool schemeMayHaveChanged)
    {
    if (powerManaged && IsMonotonicPowerRefreshDue(
            _lastBaseHealStamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency,
            TimeSpan.FromSeconds(30)) &&
        tunerPlanActive &&
        TryGetActiveSpankyScheme(out string? confirmedHealGuid) &&
        string.Equals(confirmedHealGuid, tunerGuid, StringComparison.OrdinalIgnoreCase))
    {
        long baseHealStart = Stopwatch.GetTimestamp();
        int repairedSettings = await EnsureBaseSettingsAsync(tunerGuid!, ramp, token).ConfigureAwait(false);
        double baseHealMs = Stopwatch.GetElapsedTime(baseHealStart).TotalMilliseconds;
        if (baseHealMs >= 200)
            LogService.Info("power", $"ADAPTIVE_BASE_HEAL_SLOW ms={baseHealMs:F1} repaired={repairedSettings}");
        // A zero repair count does not prove no native write was attempted:
        // a failed repair may have touched settings before rollback.
        // Always re-read the plan after self-heal to avoid stale EPP/Boost evidence.
        schemeMayHaveChanged = true;
        _lastBaseHealStamp = Stopwatch.GetTimestamp();
    }
        return schemeMayHaveChanged;
    }
}

