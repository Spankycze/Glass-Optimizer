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

    private sealed class FanAgentLoopState
    {
        internal bool AiOnly { get; init; }
        internal CancellationToken Token { get; init; }
        internal FanTrayIconService? Tray { get; set; }
        internal DateTime NextTrayRetryUtc { get; set; } = DateTime.MinValue;
        internal bool RestartRequested { get; set; }
        internal AdaptivePowerRuntimeService AdaptivePower { get; set; } = null!;
        internal AiSmartRuntimeService AiRuntime { get; set; } = null!;
        internal AiSystemResourceManagerService AiSystemRuntime { get; set; } = null!;
        internal LatestOnlyAsyncWorkLane<FanAiTickObservation> AiMaintenanceLane { get; set; } = null!;
        internal FanAgentHealthPublisher HealthPublisher { get; set; } = null!;
        internal AiSmartRuntimeDecision AiDecision { get; set; } = null!;
        internal int[] LastAppliedRpm { get; set; } = null!;
        internal DateTime[] LastApplyUtc { get; set; } = null!;
        internal bool[] SeenActiveChannel { get; set; } = null!;
        internal int[] ZeroRpmVotes { get; set; } = null!;
        internal int RpmUnderTargetVotes { get; set; }
        internal double[] SmoothedRpms { get; set; } = null!;
        internal int[] TooltipRpmBuffer { get; set; } = null!;
        internal FanAgentStageMetrics? FanTickMetrics { get; set; }
        internal DateTime LastSlowAdaptiveLogUtc { get; set; }
        internal DateTime? LastHidSuccessUtc { get; set; }
        internal string? LastHidError { get; set; }
        internal string? LastLoggedHidError { get; set; }
        internal DateTime LastHidErrorLogUtc { get; set; }
        internal bool HidWasFaulted { get; set; }
        internal double? FilteredTemp { get; set; }
        internal double? PreviousFilteredTemp { get; set; }
        internal int TargetModeRpm { get; set; }
        internal int Auto65BaseRpm { get; set; }
        internal long PhaseStart { get; set; }
        internal long AfterProfile { get; set; }
        internal long AfterTelemetry { get; set; }
        internal long AfterHid { get; set; }
        internal long AfterAi { get; set; }
        internal long BeforeAdaptivePower { get; set; }
        internal long AfterPower { get; set; }
        internal long AfterHealth { get; set; }
        internal FanProfile Profile { get; set; } = null!;
        internal CpuTemperatureService.CpuTelemetrySample Telemetry { get; set; }
        internal int[]? LiveRpms { get; set; }
        internal FanTrayState TrayState { get; set; }
        internal int FanWriteChannels { get; set; }
        internal int FanWriteAttempts { get; set; }
        internal bool TempValid { get; set; }
        internal double NextFilteredTemp { get; set; }
        internal double Trend { get; set; }
    }

    private static async Task FanAgentInitializeAsync(FanAgentLoopState state)
    {
            // RAM Guard is a separate application. Never enumerate, kill, or clean
            // its processes/startup entries as a side effect of starting fan control.
            // Legacy cleanup is not part of the fan agent lifecycle.
            if (!state.AiOnly)
            {
                MarkAgentVersionRunning();
                WriteHeartbeat(force: true);
                EnsureStartupAgentRegistered();
            }

            if (!state.AiOnly)
            {
                try { state.Tray = FanTrayIconService.StartOnMessageThread(); }
                catch (Exception ex)
                {
                    state.NextTrayRetryUtc = DateTime.UtcNow.AddSeconds(5);
                    LogService.Error("lianli", "Fan tray icon startup failed", ex);
                }

                // Apply the saved fan profile before starting the automatic control loop.
                await ApplySavedProfileAsync(state.Token).ConfigureAwait(false);
            }

            state.AdaptivePower = new AdaptivePowerRuntimeService();
            state.AiRuntime = new AiSmartRuntimeService();
            state.AiSystemRuntime = new AiSystemResourceManagerService();
            // FAN/HID and hot temperature polling must not wait for optional
            // service/task/driver AI observation or A/B/A mutation work.
            // The lane is single-flight, coalesces obsolete epochs, and is
            // drained on exit BEFORE the FanAgent singleton mutex is released.
            state.AiMaintenanceLane =
                new LatestOnlyAsyncWorkLane<FanAiTickObservation>(
                    async (sample, ct) =>
                    {
                        bool evidenceFresh = sample.CanUseEvidence(
                            DateTime.UtcNow, ForegroundProcessProbe.GetWindowIdentity());
                        // A stuck WMI/SCM call must not freeze the single AI lane
                        // forever. The timeout uses the same cancellation contract
                        // as shutdown; write-ahead/journal recovery stays intact.
                        using var tickCts = CancellationTokenSource
                            .CreateLinkedTokenSource(ct);
                        tickCts.CancelAfter(TimeSpan.FromSeconds(60));
                        await state.AiSystemRuntime.TickAsync(
                            sample.RealIdle,
                            sample.CpuPercent,
                            tickCts.Token,
                            evidenceFresh ? sample.Status : null,
                            evidenceFresh ? sample.Config : null,
                            evidenceFresh).ConfigureAwait(false);
                    },
                    ex => LogService.Error("ai-system",
                        "Async AI maintenance lane failed", ex),
                    state.Token);
            // Drain the latest health snapshot before the singleton mutex is released.
            state.HealthPublisher = new FanAgentHealthPublisher(AgentHealthPath);
            state.AiDecision = new(
                false, "OFF", "None", 0, 0, 0,
                "AI Smart Runtime čeká na první vzorek.",
                "n=0", "none", 0, false, false);
            state.LastAppliedRpm = new[] { -1, -1, -1, -1 };
            state.LastApplyUtc = new[] { DateTime.MinValue, DateTime.MinValue, DateTime.MinValue, DateTime.MinValue };
            state.SeenActiveChannel = new bool[4];
            state.ZeroRpmVotes = new int[4];
            state.RpmUnderTargetVotes = 0;
            state.SmoothedRpms = new double[4];
            state.TooltipRpmBuffer = new int[4];
            // Phase counters and 60s Process handle snapshots are diagnostics,
            // not fan safety inputs. No periodic diagnostic work in normal mode.
            state.FanTickMetrics = LogService.PerformanceDiagnosticsEnabled
                ? new FanAgentStageMetrics() : null;
            state.LastSlowAdaptiveLogUtc = DateTime.MinValue;
            state.LastHidSuccessUtc = null;
            state.LastHidError = null;
            state.LastLoggedHidError = null;
            state.LastHidErrorLogUtc = DateTime.MinValue;
            state.HidWasFaulted = false;
            state.FilteredTemp = null;
            state.PreviousFilteredTemp = null;
            FanProfile initial = Load();
            int targetModeRpm;
            int auto65BaseRpm;
            if (!RustNativeCore.TryFanProfileClampInitialRpms(
                    initial.TargetRpm,
                    LianLiSlInfinityService.MaximumRpm,
                    out targetModeRpm,
                    out auto65BaseRpm))
            {
                targetModeRpm = Math.Clamp(initial.TargetRpm, 700,
                    LianLiSlInfinityService.MaximumRpm);
                auto65BaseRpm = Math.Clamp(
                    Math.Max(initial.TargetRpm, 1620),
                    1620,
                    LianLiSlInfinityService.MaximumRpm);
            }
            state.TargetModeRpm = targetModeRpm;
            state.Auto65BaseRpm = auto65BaseRpm;
    }

    private static async Task<bool> FanLoopHeadPhaseAsync(FanAgentLoopState state)
    {
                if (!state.AiOnly && HasUpdateRestartRequest())
                {
                    LogService.Info("lianli", "FAN_AGENT_UPDATE_RESTART_ACCEPTED");
                    state.RestartRequested = true;
                    return true;
                }

                if (!state.AiOnly) WriteHeartbeat();
                if (!state.AiOnly && state.Tray == null && DateTime.UtcNow >= state.NextTrayRetryUtc)
                {
                    try
                    {
                        state.Tray = FanTrayIconService.StartOnMessageThread();
                        LogService.Info("lianli", "FAN_TRAY_RECOVERED");
                    }
                    catch (Exception ex)
                    {
                        state.NextTrayRetryUtc = DateTime.UtcNow.AddSeconds(10);
                        LogService.Error("lianli", "Fan tray icon retry failed", ex);
                    }
                }
                state.Tray?.PumpMessages();

                while (state.Tray != null && state.Tray.TryDequeueAction(out FanTrayAction action))
                {
                    if (action == FanTrayAction.RestartAgent)
                    {
                        state.RestartRequested = true;
                        break;
                    }

                    await HandleTrayActionAsync(action, state.Token).ConfigureAwait(false);
                }
                return state.RestartRequested;
    }
}

