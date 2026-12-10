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

    private async Task<(bool SchemeMayHaveChanged, bool TransitionBoostKnown, int TransitionBoost, bool TargetEppConfirmed, bool NativeTransitionVerified, string ActiveGuid)> TickTransitionEnterPhaseAsync(CancellationToken token, ProcessLoadSample processSample, double load, double rawLoad, RuntimeMode desired, string? tunerGuid, bool tunerEppKnown, int actualTunerEpp, bool schemeMayHaveChanged, bool transitionBoostKnown, int transitionBoost, int learnedEpp, bool modeChangingGate, AdaptiveRampTargets ramp)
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
}

