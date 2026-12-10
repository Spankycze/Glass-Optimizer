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

    private static void FanLoopControlPhase(FanAgentLoopState state)
    {
                if (state.TempValid)
                {
                    state.FilteredTemp = state.NextFilteredTemp;
                    state.PreviousFilteredTemp = state.FilteredTemp;

                    if (state.Profile.CpuTempTargetEnabled)
                    {
                        state.Auto65BaseRpm = CalculateTargetTemperatureRpm(
                            state.Auto65BaseRpm,
                            state.FilteredTemp.Value,
                            state.Profile.CpuTempTargetC,
                            state.Trend);
                        int requestedTargetRpm = state.Profile.AiSmartRuntimeEnabled
                            ? state.AiRuntime.AdjustAuto65Target(state.Auto65BaseRpm, state.AiDecision)
                            : state.Auto65BaseRpm;
                        state.TargetModeRpm = state.Profile.AiSmartRuntimeEnabled
                            ? AiFanTargetStabilityPolicy.Stabilize(
                                state.LastAppliedRpm[0],
                                requestedTargetRpm,
                                state.Telemetry.Celsius,
                                state.AiDecision.PredictedTemp10s,
                                state.AiDecision.AnomalyScore,
                                state.AiDecision.Confidence,
                                state.AdaptivePower.WorkloadClass)
                            : requestedTargetRpm;

                        DateTime applyCheckUtc = DateTime.UtcNow;
                        bool shouldApplyAuto65;
                        if (!RustNativeCore.TryFanProfileShouldApplyRpm(
                                state.LastAppliedRpm[0],
                                state.TargetModeRpm,
                                state.LastApplyUtc[0],
                                applyCheckUtc,
                                TimeSpan.FromSeconds(20),
                                out shouldApplyAuto65))
                        {
                            bool materiallyChanged =
                                state.LastAppliedRpm[0] < 0 ||
                                Math.Abs(state.TargetModeRpm - state.LastAppliedRpm[0]) >= 75;
                            bool stale =
                                FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                                    state.LastApplyUtc[0], applyCheckUtc, TimeSpan.FromSeconds(20));
                            shouldApplyAuto65 = materiallyChanged || stale;
                        }

                        if (shouldApplyAuto65)
                        {
                            try
                            {
                                state.FanWriteAttempts++;
                                state.FanWriteChannels += 4;
                                LianLiSlInfinityService.SetAllFanRpm(state.TargetModeRpm);
                                for (int channel = 0; channel < 4; channel++)
                                {
                                    state.LastAppliedRpm[channel] = state.TargetModeRpm;
                                    state.LastApplyUtc[channel] = DateTime.UtcNow;
                                }
                            }
                            catch (Exception ex)
                            {
                                state.TrayState = FanTrayState.Error;
                                LogService.Error("lianli", "CPU target temperature fan control failed", ex);
                            }
                        }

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
                    else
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
                else
                {
                    state.TrayState = state.TrayState == FanTrayState.Error ? state.TrayState : FanTrayState.Warning;
                }
    }

}
