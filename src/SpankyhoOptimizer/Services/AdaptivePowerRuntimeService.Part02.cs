using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{
    public async Task TickAsync(
        CpuTemperatureService.CpuTelemetrySample telemetry,
        int[]? fanRpms,
        bool auto65Enabled,
        bool aiSmartEnabled,
        AiSmartRuntimeDecision aiDecision,
        CancellationToken token)
    {
        // Enumerating all Windows processes and querying native CPU counters
        // can stall the caller; isolate that cold work from the UI thread.
        await _tickGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (sampleHandled, processSample, previousCpuLoadKnown, userInputIdle, reuseProcessSnapshot) = await TickSamplePhaseAsync(telemetry, token);
            if (sampleHandled) return;
            var (loadHandled, load, rawLoad, workload, realIdle, observedWorkload, currentValues, statusModeText) = await TickLoadPhaseAsync(telemetry, aiSmartEnabled, aiDecision, token, processSample!, previousCpuLoadKnown, userInputIdle, reuseProcessSnapshot);
            if (loadHandled) return;
            TickPublishPhase(processSample!, telemetry, fanRpms, auto65Enabled, load, rawLoad, workload, realIdle, observedWorkload, currentValues, statusModeText);
        }
        finally { _tickGate.Release(); }
    }
}
