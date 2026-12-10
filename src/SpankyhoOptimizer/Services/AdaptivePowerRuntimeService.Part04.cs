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

    private async Task<(bool, string?, bool, bool, bool, int, int, bool, int, bool, bool)> TickEppTunerAsync(CpuTemperatureService.CpuTelemetrySample telemetry, bool aiSmartEnabled, CancellationToken token, ProcessLoadSample processSample, double load, bool realIdle, bool powerManaged, RuntimeMode desired)
    {
    bool verifyDue = IsMonotonicPowerRefreshDue(
        _lastApplyStamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency,
        TimeSpan.FromSeconds(30));

    // Measure and learn one reversible CPU EPP value exclusively on our own
    // Spankyho Performance scheme. The original 20 EPP is restored automatically
    // when game/mode/temperature changes, or if A/B/A fails.
    // Query the current Windows power scheme once per FanAgent cycle.
    // An external plan switch is still detected next tick; after an in-cycle
    // powercfg /setactive, re-read before publishing the status.
    bool planActive = TryGetActiveSpankyScheme(out string? tunerGuid) &&
        !string.IsNullOrWhiteSpace(tunerGuid);
    bool tunerPlanActive = powerManaged && planActive;
    bool schemeMayHaveChanged = false;
    // The transition path and status output may need the same Boost key.
    // Reuse only this tick's native read, never one from an older tick.
    bool transitionBoostKnown = false;
    int transitionBoost = -1;
    int actualTunerEpp = -1;
    bool tunerEppKnown = tunerPlanActive &&
        TryReadAcSetting(tunerGuid!, EppSetting, out actualTunerEpp);
    bool eppBalancedStable = AiEppTrialOpportunityPolicy.HasMonotonicStableBalancedWindow(
        desired == RuntimeMode.Balanced, _mode == RuntimeMode.Balanced,
        _lastModeTransitionStamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency);
    int learnedEpp = await _eppTuner.TickAsync(
        tunerPlanActive && aiSmartEnabled && AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(),
        desired == RuntimeMode.Balanced,
        processSample.GameActive, realIdle, load, telemetry.Celsius,
        tunerPlanActive ? tunerGuid : null, actualTunerEpp, token,
        stableBalancedMode: eppBalancedStable).ConfigureAwait(false);
    bool adaptiveTransition;
    bool shouldEnterTransition;
    bool modeChangingGate;
    if (RustNativeCore.TryAdaptivePowerEvaluateTransitionGate(
            powerManaged, tunerPlanActive, (int)desired, (int)_mode, verifyDue,
            actualTunerEpp, learnedEpp, out int transitionMask))
    {
        adaptiveTransition = (transitionMask & RustNativeCore.AdaptiveTransitionFlagAdaptive) != 0;
        shouldEnterTransition = (transitionMask & RustNativeCore.AdaptiveTransitionFlagShouldEnter) != 0;
        modeChangingGate = (transitionMask & RustNativeCore.AdaptiveTransitionFlagModeChanging) != 0;
    }
    else
    {
        adaptiveTransition = desired == RuntimeMode.Balanced &&
            tunerPlanActive && actualTunerEpp != learnedEpp;
        modeChangingGate = desired != _mode;
        shouldEnterTransition = powerManaged &&
            (modeChangingGate || verifyDue || adaptiveTransition) &&
            tunerPlanActive;
    }
        return (planActive, tunerGuid, tunerPlanActive, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, actualTunerEpp, tunerEppKnown, learnedEpp, shouldEnterTransition, modeChangingGate);
    }

    private async Task<(double, bool, bool, int)> TickTransitionAndHealAsync(CancellationToken token, ProcessLoadSample processSample, double load, double rawLoad, bool powerManaged, RuntimeMode desired, string? tunerGuid, bool tunerPlanActive, bool schemeMayHaveChanged, bool transitionBoostKnown, int transitionBoost, int actualTunerEpp, bool tunerEppKnown, int learnedEpp, bool shouldEnterTransition, bool modeChangingGate)
    {
    // Režimové náběhové cíle se počítají jednou za tick a používají je obě
    // cesty – mutace při přepnutí režimu i self-heal – aby self-heal léčil
    // tutéž cílovou hodnotu a nebojoval s právě přepnutým režimem.
    AdaptiveRampTargets ramp = RampTargetsFor(desired);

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
        return (load, schemeMayHaveChanged, transitionBoostKnown, transitionBoost);
    }

    private ((int Epp, int Boost), string) TickStatusReads(bool planActive, bool powerManaged, string? tunerGuid, bool schemeMayHaveChanged, bool transitionBoostKnown, int transitionBoost, int actualTunerEpp, bool tunerEppKnown)
    {
    string? statusGuid = tunerGuid;
    bool statusPlanActive = schemeMayHaveChanged
        ? TryGetActiveSpankyScheme(out statusGuid)
        : planActive;
    var currentValues = (Epp: -1, Boost: -1);
    if (statusPlanActive && statusGuid != null)
    {
        // Same scheme and unchanged power settings: use the EPP read from
        // this tick's tuning preflight. Any in-cycle mutation/plan switch
        // still performs a fresh read-back. Write guards are unaffected.
        if (CanReuseEppStatusRead(
                tunerEppKnown, schemeMayHaveChanged, statusGuid, tunerGuid))
            currentValues.Epp = actualTunerEpp;
        else if (TryReadAcSetting(statusGuid, EppSetting, out int actualEpp))
            currentValues.Epp = actualEpp;
        if (CanReuseBoostStatusRead(transitionBoostKnown, schemeMayHaveChanged,
                statusGuid, tunerGuid))
            currentValues.Boost = transitionBoost;
        else if (TryReadAcSetting(statusGuid, BoostSetting, out int actualBoost))
            currentValues.Boost = actualBoost;
    }
    string statusModeText = RustNativeCore.TryAdaptivePowerClassifyStatusMode(
        powerManaged, statusPlanActive, (int)_mode, out int statusModeCode)
        ? statusModeCode switch
        {
            RustNativeCore.AdaptiveStatusModeObservationAiOff => "Observation (AI off)",
            RustNativeCore.AdaptiveStatusModeObservationNoPlan => "Observation (no Spanky plan)",
            RustNativeCore.AdaptiveStatusModeIdle => nameof(RuntimeMode.Idle),
            RustNativeCore.AdaptiveStatusModeBalanced => nameof(RuntimeMode.Balanced),
            RustNativeCore.AdaptiveStatusModePerformance => nameof(RuntimeMode.Performance),
            _ => "Observation (EPP unverified)"
        }
        : !powerManaged ? "Observation (AI off)"
        : !statusPlanActive ? "Observation (no Spanky plan)"
        : _mode == RuntimeMode.Unknown ? "Observation (EPP unverified)"
        : _mode.ToString();
        return (currentValues, statusModeText);
    }
}

