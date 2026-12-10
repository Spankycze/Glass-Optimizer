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
        var (transitionSchemeMayHaveChanged, newBoostKnown, newTransitionBoost) = await TickTransitionPhaseAsync(token, processSample, load, rawLoad, desired, tunerGuid, tunerEppKnown, actualTunerEpp, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, learnedEpp, shouldEnterTransition, modeChangingGate, ramp);
        schemeMayHaveChanged = await TickHealPhaseAsync(token, powerManaged, tunerPlanActive, tunerGuid, ramp, transitionSchemeMayHaveChanged);
        return (load, schemeMayHaveChanged, newBoostKnown, newTransitionBoost);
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

