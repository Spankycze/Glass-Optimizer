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

    private async Task<(int Flow, ServiceController Controller)> EvaluateServiceGateAsync(bool quietEnough, CancellationToken token, string name, AiSystemRuntimeItemState state, ServiceControllerStatus status, bool statusRunning)
    {
        using var controller = new ServiceController(name);
        var (postInput, managedLiveStart, cachedWakeDecision, cachedStartStillOwned, cachedShouldRelease, cachedRecentDemand, canStop, dependentRunning) =
            BuildServicePostInput(controller, quietEnough, name, state, statusRunning);
        if (RustNativeCore.TryEvaluateServicePostControllerGate(in postInput, out int postGate))
            return await EvaluateServiceGateNativeAsync(postGate, controller, token, name, state, managedLiveStart, cachedWakeDecision);
        return await EvaluateServiceGateFallbackAsync(
            controller, token, name, state, status, quietEnough, managedLiveStart, cachedWakeDecision,
            cachedStartStillOwned, cachedShouldRelease, cachedRecentDemand, canStop, dependentRunning);
    }
}

