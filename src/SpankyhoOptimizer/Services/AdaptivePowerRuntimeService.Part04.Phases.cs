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
        return await TickTransitionEnterPhaseAsync(token, processSample, load, rawLoad, desired, tunerGuid, tunerEppKnown, actualTunerEpp, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, learnedEpp, modeChangingGate, ramp);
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

