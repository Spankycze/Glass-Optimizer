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

    private static void FanLoopSensePhase(FanAgentLoopState state)
    {
                state.PhaseStart = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
                state.Profile = Load();
                state.AfterProfile = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
                state.Telemetry = HardwareTelemetryBridgeService.ReadBestTelemetry();
                state.AfterTelemetry = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
                state.LiveRpms = null;
                state.TrayState = FanTrayState.Ok;

                if (!state.AiOnly)
                {
                    try
                    {
                        state.LiveRpms = LianLiSlInfinityService.ReadFanRpms();
                        state.LastHidSuccessUtc = DateTime.UtcNow;
                        state.LastHidError = null;
                        if (state.HidWasFaulted)
                        {
                            state.HidWasFaulted = false;
                            state.LastLoggedHidError = null;
                            LogService.Info("lianli", "FAN_HID_RECOVERED");
                        }

                        for (int i = 0; i < Math.Min(4, state.LiveRpms.Length); i++)
                        {
                            int rpm = state.LiveRpms[i];
                            if (RustNativeCore.TryFanProfileStepRpmChannel(
                                    rpm,
                                    state.SmoothedRpms[i],
                                    state.SeenActiveChannel[i],
                                    state.ZeroRpmVotes[i],
                                    out double nextSmoothed,
                                    out bool nextSeenActive,
                                    out int nextZeroVotes,
                                    out bool channelFault))
                            {
                                state.SmoothedRpms[i] = nextSmoothed;
                                state.SeenActiveChannel[i] = nextSeenActive;
                                state.ZeroRpmVotes[i] = nextZeroVotes;
                                if (channelFault)
                                    state.TrayState = FanTrayState.Error;
                            }
                            else
                            {
                                state.SmoothedRpms[i] = state.SmoothedRpms[i] <= 0
                                    ? rpm
                                    : state.SmoothedRpms[i] * 0.65 + rpm * 0.35;

                                if (rpm > 100)
                                {
                                    state.SeenActiveChannel[i] = true;
                                    state.ZeroRpmVotes[i] = 0;
                                }
                                else if (state.SeenActiveChannel[i])
                                {
                                    state.ZeroRpmVotes[i]++;
                                    if (state.ZeroRpmVotes[i] >= 3)
                                        state.TrayState = FanTrayState.Error;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        state.TrayState = FanTrayState.Warning;
                        state.LastHidError = ex.GetBaseException().Message;
                        state.HidWasFaulted = true;

                        DateTime now = DateTime.UtcNow;
                        bool changed = !string.Equals(state.LastLoggedHidError, state.LastHidError, StringComparison.Ordinal);
                        if (changed || FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                                state.LastHidErrorLogUtc, now, TimeSpan.FromSeconds(30)))
                        {
                            state.LastLoggedHidError = state.LastHidError;
                            state.LastHidErrorLogUtc = now;
                            LogService.Error("lianli", "Fan tray RPM read failed", ex);
                        }
                    }
                }

                state.AfterHid = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
                state.AiDecision = state.AiRuntime.Tick(
                    state.Profile.AiSmartRuntimeEnabled,
                    state.Telemetry,
                    state.LiveRpms,
                    state.TargetModeRpm,
                    state.LiveRpms != null,
                    state.AdaptivePower.GameActive,
                    state.AdaptivePower.RealIdle,
                    state.AdaptivePower.LoadPercent,
                    state.AdaptivePower.LastBlocker,
                    state.AdaptivePower.WorkloadClass);
                state.AfterAi = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
    }

    private static void FanLoopTempPhase(FanAgentLoopState state)
    {
                state.FanWriteChannels = 0;
                state.FanWriteAttempts = 0;

                state.TempValid = false;
                state.NextFilteredTemp = 0;
                state.Trend = 0;
                if (!state.AiOnly && state.Telemetry.Celsius is double rawTemp)
                {
                    if (RustNativeCore.TryFanProfileFilterTemperature(
                            rawTemp,
                            state.FilteredTemp,
                            state.PreviousFilteredTemp,
                            out bool rustValid,
                            out double rustFiltered,
                            out double rustTrend))
                    {
                        state.TempValid = rustValid;
                        state.NextFilteredTemp = rustFiltered;
                        state.Trend = rustTrend;
                    }
                    else if (rawTemp > 5 && rawTemp < 150)
                    {
                        state.TempValid = true;
                        state.NextFilteredTemp = state.FilteredTemp.HasValue
                            ? state.FilteredTemp.Value * 0.72 + rawTemp * 0.28
                            : rawTemp;
                        state.Trend = state.PreviousFilteredTemp.HasValue
                            ? state.NextFilteredTemp - state.PreviousFilteredTemp.Value
                            : 0;
                    }
                }
    }
}

