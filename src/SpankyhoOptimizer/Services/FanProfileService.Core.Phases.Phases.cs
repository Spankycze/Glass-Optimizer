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

    private static async Task FanAgentStartupPhaseAsync(FanAgentLoopState state)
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
    }

    private static void FanAgentStateInitPhase(FanAgentLoopState state)
    {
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
}

