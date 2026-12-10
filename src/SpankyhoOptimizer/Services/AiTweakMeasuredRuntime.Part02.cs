using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    private async Task EvaluateMeasuredAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, bool realIdle,
        double load, bool gameActive, AiSystemPerformanceSample? supplied, CancellationToken token)
    {
        if (await EvaluateMeasuredInitPhaseAsync(defs, token)) return;
        if (await EvaluateMeasuredCleanupPhaseAsync(config, defs, token)) return;
        var (sampleBlocked, sample) = await EvaluateMeasuredSamplePhaseAsync(supplied, token, gameActive, load, defs);
        if (sampleBlocked) return;
        var (trialBlocked, trial) = await EvaluateMeasuredTrialStartPhaseAsync(config, defs, token, sample);
        if (trialBlocked) return;
        await EvaluateMeasuredSamplePhase2Async(config, defs, token, sample, trial!);
    }
}
