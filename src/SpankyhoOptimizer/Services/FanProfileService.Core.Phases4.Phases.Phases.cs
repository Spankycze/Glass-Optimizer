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

    private static int[]? FanLoopPowerTickTailPhase(FanAgentLoopState state)
    {
        state.AfterPower = state.FanTickMetrics is null ? 0 : Stopwatch.GetTimestamp();
        if (!state.AiOnly && state.FanTickMetrics is not null)
        {
            double adaptivePowerMs = Stopwatch.GetElapsedTime(state.BeforeAdaptivePower, state.AfterPower).TotalMilliseconds;
            double fanControlMs = Stopwatch.GetElapsedTime(state.AfterAi, state.BeforeAdaptivePower).TotalMilliseconds;
            if (adaptivePowerMs + fanControlMs >= 200 &&
                FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                    state.LastSlowAdaptiveLogUtc, DateTime.UtcNow, TimeSpan.FromMinutes(1)))
            {
                state.LastSlowAdaptiveLogUtc = DateTime.UtcNow;
                LogService.Info("lianli",
                    $"FAN_POWER_SLOW adaptiveMs={adaptivePowerMs:F1} " +
                    $"fanControlMs={fanControlMs:F1} " +
                    $"fanWriteAttempts={state.FanWriteAttempts} fanWriteChannels={state.FanWriteChannels} " +
                    $"dominant={(adaptivePowerMs >= fanControlMs ? "adaptive" : "fanControl")}");
            }
        }
        // Use already-running FanAgent; no third tray process, scheduler or polling thread.
        AiSystemSmoothnessGuardService.SampleIfDue(
            state.AdaptivePower.CpuLoadKnown ? state.AdaptivePower.LoadPercent : double.NaN,
            state.AdaptivePower.GameActive);
        // Automatic, bounded off-thread CPU Sets/wake-latency evidence;
        // never changes affinity or timer resolution.
        // Always deliver the current admission state, including AI-OFF,
        // game activation or lost CPU evidence: a ThreadPool-queued
        // sample must not run later under an obsolete workload.
        AiSchedulerAutoEvidenceService.QueueIfDue(
            state.AdaptivePower.CurrentAiConfig is { Enabled: true, SelfOptimizationEnabled: true },
            state.AdaptivePower.CpuLoadKnown ? state.AdaptivePower.LoadPercent : double.NaN,
            state.AdaptivePower.GameActive);

        // AI maintenance can perform slow service/driver probes or
        // write-ahead journal I/O. The fan safety loop publishes its
        // latest immutable epoch without blocking on that work.
        // The dedicated lane preserves exactly one AI writer.
        state.AiMaintenanceLane.Submit(new FanAiTickObservation(
            DateTime.UtcNow,
            state.AdaptivePower.RealIdle,
            state.AdaptivePower.LoadPercent,
            state.AdaptivePower.CpuLoadKnown,
            state.AdaptivePower.CurrentStatus,
            state.AdaptivePower.CurrentAiConfig));

        // Reuse the fixed-size four-channel buffer instead of allocating
        // an array and a LINQ iterator every 1-5-second agent tick.
        int[]? tooltipRpms = state.LiveRpms == null ? null : state.TooltipRpmBuffer;
        if (tooltipRpms != null)
        {
            for (int channel = 0; channel < tooltipRpms.Length; channel++)
            {
                tooltipRpms[channel] = RustNativeCore.TryFanProfileRoundTooltipRpm(
                        state.SmoothedRpms[channel], out int roundedRpm)
                    ? roundedRpm
                    : (int)Math.Round(state.SmoothedRpms[channel] / 15d) * 15;
            }
        }

        // Avoid assembling CPU/RPM/mode strings every 1–1.5s when
        // Explorer won't be notified. Status changes bypass the
        return tooltipRpms;
    }
}

