using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    private static void FanLoopTargetPhase(FanAgentLoopState state)
    {
        FanLoopTargetPhasePhase(state);
    }

    private static void FanLoopReadbackPhase(FanAgentLoopState state)
    {
        if (state.LiveRpms != null)
        {
            if (FanRpmReadbackPolicy.TryAverageActive(state.LiveRpms, out double averageReadback))
            {
                bool shouldSelfHeal;
                int updatedVotes;
                bool selfHealEvaluated = RustNativeCore.TryFanProfileEvaluateUnderTargetSelfHeal(
                        averageReadback,
                        state.TargetModeRpm,
                        state.RpmUnderTargetVotes,
                        out updatedVotes,
                        out shouldSelfHeal);
                state.RpmUnderTargetVotes = updatedVotes;
                if (!selfHealEvaluated)
                {
                    if (averageReadback < state.TargetModeRpm - 220)
                        state.RpmUnderTargetVotes++;
                    else
                        state.RpmUnderTargetVotes = 0;
                    shouldSelfHeal = state.RpmUnderTargetVotes >= 3;
                }

                if (shouldSelfHeal)
                {
                    try
                    {
                        state.FanWriteAttempts++;
                        state.FanWriteChannels += 4;
                        LianLiSlInfinityService.SetAllFanRpm(state.TargetModeRpm);
                        state.RpmUnderTargetVotes = 0;
                        state.LastApplyUtc[0] = DateTime.UtcNow;
                        LogService.Info(
                            "lianli",
                            $"AUTO65_RPM_SELF_HEAL target={state.TargetModeRpm} avg={averageReadback:0}");
                    }
                    catch (Exception ex)
                    {
                        state.TrayState = FanTrayState.Error;
                        LogService.Error("lianli", "AUTO65 RPM self-heal failed", ex);
                    }
                }
            }
        }
    }

    private static void FanLoopCurvePhase(FanAgentLoopState state)
    {
        // A single clock snapshot keeps the four stale checks consistent.
        DateTime curveCheckUtc = DateTime.UtcNow;
        for (int channel = 0; channel < 4; channel++)
        {
            bool enabled = state.Profile.ChannelCurveEnabled[channel] || state.Profile.AutoCurveEnabled;
            if (!enabled) continue;

            int rpm = state.Profile.ChannelCurveEnabled[channel]
                ? CalculateChannelCurveRpm(state.Profile, channel, state.FilteredTemp.Value)
                : CalculateCurveRpm(state.Profile, state.FilteredTemp.Value);

            bool shouldApplyChannel;
            if (!RustNativeCore.TryFanProfileShouldApplyRpm(
                    state.LastAppliedRpm[channel],
                    rpm,
                    state.LastApplyUtc[channel],
                    curveCheckUtc,
                    TimeSpan.FromSeconds(20),
                    out shouldApplyChannel))
            {
                bool materiallyChanged = state.LastAppliedRpm[channel] < 0 || Math.Abs(rpm - state.LastAppliedRpm[channel]) >= 75;
                bool stale = FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                    state.LastApplyUtc[channel], curveCheckUtc, TimeSpan.FromSeconds(20));
                shouldApplyChannel = materiallyChanged || stale;
            }
            if (!shouldApplyChannel) continue;

            try
            {
                state.FanWriteAttempts++;
                state.FanWriteChannels++;
                LianLiSlInfinityService.SetFanRpm(channel, rpm, state.Profile.ChannelMaxRpms[channel]);
                state.LastAppliedRpm[channel] = rpm;
                state.LastApplyUtc[channel] = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                state.TrayState = FanTrayState.Error;
                LogService.Error("lianli", $"Fan curve apply failed channel={channel + 1}", ex);
            }
        }
    }
}

