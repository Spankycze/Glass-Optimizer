using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private (RustNativeCore.AiServicePostControllerInputNative PostInput, int ManagedLiveStart, string? CachedWakeDecision, bool CachedStartStillOwned, bool CachedShouldRelease, bool CachedRecentDemand, bool CanStop, bool DependentRunning) BuildServicePostInput(
        ServiceController controller, bool quietEnough, string name, AiSystemRuntimeItemState state, bool statusRunning)
    {
        int managedLiveStart = state.Managed && state.Sleeping
            ? ReadServiceStartType(name) : -1;
        string? cachedWakeDecision = state.Managed && state.Sleeping && statusRunning && managedLiveStart >= 0
            ? AiVerifiedServiceHoldPolicy.WakeupDecision(state.OriginalServiceStart, managedLiveStart)
            : null;
        bool cachedStartStillOwned = !(state.Managed && state.Sleeping && state.PerformanceVerified) ||
            AiVerifiedServiceHoldPolicy.ServiceStartModeStillOwned(state.OriginalServiceStart, managedLiveStart);
        bool cachedShouldRelease = AiVerifiedServiceHoldPolicy.ShouldRelease(state, DateTime.UtcNow);
        bool cachedRecentDemand = !state.Managed && AiOptionalServiceDemandPolicy.HasRecentDemand(state, DateTime.UtcNow);
        bool needStopCheck = !cachedShouldRelease && !cachedRecentDemand && quietEnough && statusRunning &&
            !(state.Managed && state.Sleeping);
        bool canStop = !needStopCheck || controller.CanStop;
        bool dependentRunning = needStopCheck && canStop && HasRunningDependents(controller, name);

        var postInput = new RustNativeCore.AiServicePostControllerInputNative
        {
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            PerformanceVerified = (byte)(state.PerformanceVerified ? 1 : 0),
            StatusRunning = (byte)(statusRunning ? 1 : 0),
            WakeupRestoreOwned = (byte)(cachedWakeDecision == "restore-owned" ? 1 : 0),
            StartModeStillOwned = (byte)(cachedStartStillOwned ? 1 : 0),
            ShouldReleaseHold = (byte)(cachedShouldRelease ? 1 : 0),
            HasRecentDemand = (byte)(cachedRecentDemand ? 1 : 0),
            QuietEnough = (byte)(quietEnough ? 1 : 0),
            CanStop = (byte)(canStop ? 1 : 0),
            HasRunningDependents = (byte)(dependentRunning ? 1 : 0),
            LiveStart = managedLiveStart
        };
        return (postInput, managedLiveStart, cachedWakeDecision, cachedStartStillOwned, cachedShouldRelease, cachedRecentDemand, canStop, dependentRunning);
    }

    private async Task<(int Flow, ServiceController Controller)> EvaluateServiceGateNativeAsync(
        int postGate, ServiceController controller, CancellationToken token, string name,
        AiSystemRuntimeItemState state, int managedLiveStart, string? cachedWakeDecision)
    {
        var gateEarly = await EvaluateServiceGateEarlyPhaseAsync(postGate, controller, token, name, state, managedLiveStart, cachedWakeDecision);
        if (gateEarly.Handled) return gateEarly.Value;
        return await EvaluateServiceGateHoldPhaseAsync(postGate, controller, token, name, state);
    }
}

