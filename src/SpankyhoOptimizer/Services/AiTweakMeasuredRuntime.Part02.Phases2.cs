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

    private async Task EvaluateMeasuredSamplePhase2Async(AiSystemRuntimeConfig config, TweakDefinition[] defs, CancellationToken token, AiSystemPerformanceSample sample, MeasuredTrial trial)
    {
        var priorSamples = trial.Baseline.Concat(trial.Candidate).Concat(trial.Reference).ToArray();
        var samples = trial.Phase == "Baseline A" ? trial.Baseline : trial.Phase == "Candidate B" ? trial.Candidate : trial.Reference;
        var tweak = defs.FirstOrDefault(t => SameTweakId(t.Id, trial.Id));
        var sampleInput = new RustNativeCore.TrialSampleNativeInput
        {
            SampleUtcTicks = sample.Utc.Ticks,
            TrialStartedUtcTicks = trial.StartedUtc.Ticks,
            MaxPriorUtcTicks = priorSamples.Length != 0 ? priorSamples.Max(s => s.Utc).Ticks : 0L,
            LastPhaseSampleUtcTicks = samples.Count != 0 ? samples[^1].Utc.Ticks : 0L,
            PhaseSampleCount = samples.Count,
            SamplesPerWindow = AiSystemPerformancePolicy.SamplesPerWindow,
            HasPriorSamples = (byte)(priorSamples.Length != 0 ? 1 : 0),
            HasBaselineWorkload = (byte)(trial.Baseline.Count > 0 ? 1 : 0),
            WorkloadMatchesBaseline = (byte)(trial.Baseline.Count == 0 || trial.Baseline[0].WorkloadKey == sample.WorkloadKey ? 1 : 0),
        };
        int nativeDecision = -1;
        bool hasNativeDecision = RustNativeCore.TryEvaluateAiTweakTrialSample(sampleInput, out nativeDecision);
        if (hasNativeDecision)
        {
            if (nativeDecision == 3)
            { await EndMeasuredTrialAsync(defs, "Inconclusive: duplicate/out-of-order sample", token).ConfigureAwait(false); return; }
            if (tweak == null) throw new InvalidOperationException("Trial catalog target missing");
            if (nativeDecision == 4)
            { await EndMeasuredTrialAsync(defs, "Inconclusive: trial timed out", token).ConfigureAwait(false); return; }
            if (nativeDecision == 5)
            { await EndMeasuredTrialAsync(defs, "Inconclusive: foreground workload changed", token).ConfigureAwait(false); return; }
        }
        else
        {
            if (priorSamples.Length != 0 && sample.Utc <= priorSamples.Max(s => s.Utc))
            { await EndMeasuredTrialAsync(defs, "Inconclusive: duplicate/out-of-order sample", token).ConfigureAwait(false); return; }
            if (tweak == null) throw new InvalidOperationException("Trial catalog target missing");
            if (sample.Utc - trial.StartedUtc > TimeSpan.FromMinutes(10))
            { await EndMeasuredTrialAsync(defs, "Inconclusive: trial timed out", token).ConfigureAwait(false); return; }
            if (trial.Baseline.Count > 0 && trial.Baseline[0].WorkloadKey != sample.WorkloadKey)
            { await EndMeasuredTrialAsync(defs, "Inconclusive: foreground workload changed", token).ConfigureAwait(false); return; }
        }
        if (_owned.TryGetValue(trial.Id, out var owned) && trial.Phase != "Baseline A")
        {
            string expected = trial.Phase == "Candidate B" ? owned.Applied : owned.Original;
            if (await _backend.CaptureAsync(tweak, token).ConfigureAwait(false) != expected)
            {
                await PreserveOverrideAsync(owned, token).ConfigureAwait(false);
                await EndMeasuredTrialAsync(defs, "Manual override preserved during experiment", token).ConfigureAwait(false);
                return;
            }
        }
        if (hasNativeDecision)
        {
            if (nativeDecision == 2) return;
        }
        else if (samples.Count != 0 && sample.Utc - samples[^1].Utc < TimeSpan.FromSeconds(5)) return;
        samples.Add(sample);
        await SavePerformanceAsync(token).ConfigureAwait(false);
        if (hasNativeDecision ? nativeDecision != 1 : samples.Count < AiSystemPerformancePolicy.SamplesPerWindow) return;
        try
        {
            if (trial.Phase == "Baseline A")
            {
                // A noisy baseline is rejected before any system change.
                string stability = AiSystemPerformancePolicy.WindowBlocker(trial.Baseline);
                if (stability.Length != 0)
                { await EndMeasuredTrialAsync(defs, "Inconclusive baseline: " + stability, token).ConfigureAwait(false); return; }
                if (await _backend.IsEnabledAsync(tweak, token).ConfigureAwait(false))
                { await EndMeasuredTrialAsync(defs, "Manual activation during baseline preserved", token).ConfigureAwait(false); return; }
                string original = await _backend.CaptureAsync(tweak, token).ConfigureAwait(false);
                owned = new(tweak.Id, Target(tweak), "ai." + tweak.Id + "." + Guid.NewGuid().ToString("N"),
                    original, _backend.ExpectedSignature(tweak), true, false, false, DateTime.UtcNow, "Measured trial pending");
                _owned[tweak.Id] = owned;
                await PersistAsync(token).ConfigureAwait(false);
                trial.Phase = "Applying B";
                await SavePerformanceAsync(token).ConfigureAwait(false);
                await ApplyMeasuredOwnedAsync(tweak, owned, token).ConfigureAwait(false);
                trial.Phase = "Candidate B"; _lastAction = "Candidate B: " + tweak.Id;
            }
            else if (trial.Phase == "Candidate B")
            {
                await RestoreOwnedAsync(tweak, owned!, token).ConfigureAwait(false);
                trial.Phase = "Reference A"; _lastAction = "Original restored; reference A: " + tweak.Id;
            }
            else
            {
                var verdict = AiSystemPerformancePolicy.Compare(trial.Baseline, trial.Candidate, trial.Reference);
                if (verdict.Accepted)
                {
                    owned = _owned[tweak.Id] with { Managed = true, Reason = "Measured accepted: " + verdict.Reason };
                    _owned[tweak.Id] = owned;
                    await PersistAsync(token).ConfigureAwait(false);
                    trial.Phase = "Accepting B";
                    await SavePerformanceAsync(token).ConfigureAwait(false);
                    await ApplyMeasuredOwnedAsync(tweak, owned, token).ConfigureAwait(false);
                    _lastAction = "Measured accepted: " + tweak.Id;
                    CompleteMeasuredTrial("Accepted", verdict.Reason, verdict.WorkImprovementPercent);
                    await SavePerformanceAsync(token).ConfigureAwait(false);
                }
                else await EndMeasuredTrialAsync(defs, verdict.Reason, token).ConfigureAwait(false);
                int cooldownSeconds = RustNativeCore.TryClampAiTweakCooldownSeconds(config.ActionCooldownSeconds, out int nativeCooldown)
                    ? nativeCooldown
                    : Math.Clamp(config.ActionCooldownSeconds, 0, 3600);
                _cooldown = DateTime.UtcNow.AddSeconds(cooldownSeconds);
                return;
            }
            await SavePerformanceAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _lastError = ex.GetBaseException().Message;
            using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await EndMeasuredTrialAsync(defs, "Failed/cancelled trial: " + _lastError, rollback.Token).ConfigureAwait(false);
            if (ex is OperationCanceledException) throw;
        }
    }
}

