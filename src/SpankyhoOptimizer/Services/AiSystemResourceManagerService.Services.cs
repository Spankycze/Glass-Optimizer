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
    private async Task EvaluateServicesAsync(
        AiSystemRuntimeConfig config,
        bool quietEnough,
        bool fullDiscovery,
        AdaptivePowerRuntimeStatus? candidatePowerStatus,
        CancellationToken token)
    {
        var (fastRecoveryOnly, recoveryCandidates, unreadableServices, serviceStates) = EvaluateServicesSetupPhase(quietEnough, fullDiscovery);
        var printState = new AiPrinterEvidenceState();
        EvaluateServicesObservePhase(serviceStates, fastRecoveryOnly, printState);
        if (await EvaluateServicesLoopPhaseAsync(config, quietEnough, fullDiscovery, candidatePowerStatus, token, fastRecoveryOnly, recoveryCandidates, serviceStates, unreadableServices)) return;
    }
}
