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
        await FanAgentStartupPhaseAsync(state).ConfigureAwait(false);
        FanAgentStateInitPhase(state);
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

