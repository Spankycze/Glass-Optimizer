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

    private static async Task<int[]?> FanLoopPowerTickPhaseAsync(FanAgentLoopState state)
    {
        state.BeforeAdaptivePower = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
        try
        {
            await state.AdaptivePower.TickAsync(
                state.Telemetry,
                state.AiOnly ? null : state.LiveRpms,
                state.Profile.CpuTempTargetEnabled,
                state.Profile.AiSmartRuntimeEnabled,
                state.AiDecision,
                state.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Adaptive runtime power tick failed", ex);
        }

        return FanLoopPowerTickTailPhase(state);
    }

    private static async Task FanLoopHealthPhaseAsync(FanAgentLoopState state, int[]? tooltipRpms)
    {
                if (!state.AiOnly && state.Tray != null)
                {
                    if (state.Tray.ShouldComposeTooltip(state.TrayState))
                    {
                        state.Tray.Update(
                            BuildTrayTooltip(
                                state.Telemetry,
                                tooltipRpms,
                                state.AdaptivePower.ModeName,
                                state.Profile.CpuTempTargetEnabled,
                                state.AdaptivePower.GameActive,
                                state.AiDecision),
                            state.TrayState);
                    }
                    else
                    {
                        // No skipped tray click/menu handling on suppressed updates.
                        state.Tray.PumpMessages();
                    }
                }

                if (!state.AiOnly) WriteHealthStatus(
                    state.HealthPublisher,
                    state.Telemetry,
                    tooltipRpms,
                    state.Profile,
                    state.AdaptivePower.ModeName,
                    state.AdaptivePower.GameActive,
                    state.AdaptivePower.RealIdle,
                    state.AdaptivePower.LoadPercent,
                    state.AiDecision,
                    state.LiveRpms != null,
                    state.LastHidSuccessUtc,
                    state.LastHidError);
                state.AfterHealth = !state.AiOnly && state.FanTickMetrics is not null ? Stopwatch.GetTimestamp() : 0;
                if (!state.AiOnly && state.FanTickMetrics is not null)
                {
                    state.FanTickMetrics.Record(state.PhaseStart, state.AfterProfile, state.AfterTelemetry,
                        state.AfterHid, state.AfterAi, state.AfterPower, state.AfterHealth);
                    state.FanTickMetrics.ReportIfDue();
                }

                bool dynamicFanControl = !state.AiOnly && (
                    state.Profile.CpuTempTargetEnabled ||
                    state.Profile.AutoCurveEnabled ||
                    Array.IndexOf(state.Profile.ChannelCurveEnabled, true) >= 0);
                bool isIdleMode = state.AdaptivePower.ModeName.Equals("Idle", StringComparison.OrdinalIgnoreCase);
                int loopDelayMs;
                if (!RustNativeCore.TryFanProfileComputeLoopDelayMs(
                        state.Telemetry.Celsius,
                        dynamicFanControl,
                        state.AdaptivePower.GameActive,
                        isIdleMode,
                        out loopDelayMs))
                {
                    loopDelayMs =
                        state.Telemetry.Celsius is double currentTemp && currentTemp >= 70
                            ? 1000
                            : dynamicFanControl
                                ? 1500
                                : state.AdaptivePower.GameActive
                                    ? 2000
                                    : isIdleMode
                                        ? 5000
                                        : 3000;
                }

                await Task.Delay(loopDelayMs, state.Token).ConfigureAwait(false);
    }
}

