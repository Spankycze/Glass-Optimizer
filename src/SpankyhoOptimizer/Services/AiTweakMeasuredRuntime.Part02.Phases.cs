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

    private async Task<bool> EvaluateMeasuredInitPhaseAsync(TweakDefinition[] defs, CancellationToken token)
    {
        await LoadPerformanceAsync(token).ConfigureAwait(false);
        if (_performance.Trial == null) AiPerformanceExperimentCoordinator.Release("system-tweaks");
        if (_performance.Trial != null)
        {
            var activeTarget = defs.FirstOrDefault(t => SameTweakId(t.Id, _performance.Trial.Id));
            if (activeTarget != null && AiAutomaticMutationGuard.IsProtectedManualSection(activeTarget))
            {
                if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return true;
                await EndMeasuredTrialAsync(defs, "Protected manual section; trial retired", token).ConfigureAwait(false);
                return true;
            }
        }
        if (!_performanceInitialized)
        {
            _performanceInitialized = true;
            if (_performance.Trial != null)
            {
                if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return true;
                await EndMeasuredTrialAsync(defs, "Interrupted trial recovered after restart; original restored", token).ConfigureAwait(false);
                return true;
            }
        }
        if (_performance.Trial?.Phase == "Recovery")
        {
            if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return true;
            await EndMeasuredTrialAsync(defs, "Pending recovery restored original", token).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private async Task<bool> EvaluateMeasuredCleanupPhaseAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, CancellationToken token)
    {
        foreach (var previous in _owned.Values.Where(x => x.Managed).ToArray())
        {
            var protectedTarget = defs.FirstOrDefault(t => SameTweakId(t.Id, previous.Id) && SameOwnedTarget(t, previous.Target));
            if (protectedTarget == null || !AiAutomaticMutationGuard.IsProtectedManualSection(protectedTarget))
                continue;
            await RestoreOwnedAsync(protectedTarget, previous, token).ConfigureAwait(false);
            _performance.LastEvidence = "Protected manual section restored: " + protectedTarget.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
            return true;
        }

        // Upgrade from613: policy changes without measured evidence are rolled back before experiments.
        var unproven = _owned.Values.FirstOrDefault(x => x.Managed && !x.Reason.StartsWith("Measured accepted", StringComparison.Ordinal)
            && (_performance.Trial == null || !SameTweakId(_performance.Trial.Id, x.Id)));
        if (unproven != null)
        {
            var t = defs.FirstOrDefault(x => SameTweakId(x.Id, unproven.Id) && SameOwnedTarget(x, unproven.Target));
            if (t == null) { _lastError = "Unproven original target missing: " + unproven.Id; return true; }
            await RestoreOwnedAsync(t, unproven, token).ConfigureAwait(false);
            _performance.LastEvidence = "Unmeasured613 policy restored: " + t.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
            return true;
        }
        foreach (var accepted in _owned.Values.Where(x => x.Managed && x.Reason.StartsWith("Measured accepted", StringComparison.Ordinal)).Take(4).ToArray())
        {
            var target = defs.FirstOrDefault(t => SameTweakId(t.Id, accepted.Id) && SameOwnedTarget(t, accepted.Target));
            if (target != null && await _backend.CaptureAsync(target, token).ConfigureAwait(false) != accepted.Applied)
                await PreserveOverrideAsync(accepted, token).ConfigureAwait(false);
        }
        return false;
    }

    private async Task<(bool Handled, AiSystemPerformanceSample Sample)> EvaluateMeasuredSamplePhaseAsync(AiSystemPerformanceSample? supplied, CancellationToken token, bool gameActive, double load, TweakDefinition[] defs)
    {
        var sample = supplied ?? await _probe.SampleAsync(token).ConfigureAwait(false);
        _latestSample = sample;
        string blocker = RustNativeCore.TryEvaluateAiTweakSampleGuard(_utcNow(), sample.Utc, gameActive, load, out string nativeGuard)
            ? (nativeGuard.Length != 0 ? nativeGuard : AiSystemPerformancePolicy.SampleBlocker(sample))
            : (Math.Abs((_utcNow() - sample.Utc).TotalSeconds) > 15 ? "Stale/future sample" :
                gameActive ? "Game guard" : load > 35 ? "High-load guard" : AiSystemPerformancePolicy.SampleBlocker(sample));
        if (blocker.Length != 0)
        {
            if (_performance.Trial != null) await EndMeasuredTrialAsync(defs, "Inconclusive: " + blocker, token).ConfigureAwait(false);
            else _performance.LastEvidence = blocker;
            return (true, sample);
        }
        return (false, sample);
    }

    private async Task<(bool Handled, MeasuredTrial? Trial)> EvaluateMeasuredTrialStartPhaseAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, CancellationToken token, AiSystemPerformanceSample sample)
    {
        var trial = _performance.Trial;
        if (trial == null)
        {
            if (DateTime.UtcNow < _cooldown) return (true, trial);
            var next = defs.FirstOrDefault(t => !AiAutomaticMutationGuard.IsProtectedManualSection(t) &&
                AiTweakRuntimePolicy.DeferredReason(t).Length == 0 &&
                _backend.DeferredReason(t).Length == 0 && AiSystemPerformancePolicy.CandidateDeferredReason(t, sample.ActiveComponents).Length == 0 &&
                (!_owned.TryGetValue(t.Id, out var own) || (!own.Managed && !own.Suppressed)) &&
                !_performance.History.Any(h => SameTweakId(h.Id, t.Id)));
            if (next == null) { _performance.LastEvidence = "No applicable observable performance candidate"; return (true, trial); }
            if (await _backend.IsEnabledAsync(next, token).ConfigureAwait(false)) return (true, trial);
            long observationStamp = Stopwatch.GetTimestamp();
            if (!_observed.TryGetValue(next.Id, out var since))
                _observed[next.Id] = since = observationStamp;
            int observationSeconds = RustNativeCore.TryClampAiTweakObservationSeconds(config.ObservationSeconds, out int nativeObsSeconds)
                ? nativeObsSeconds
                : Math.Clamp(config.ObservationSeconds > 0 ? config.ObservationSeconds : 180, 0, 3600);
            if (!AiTweakMonotonicTimingPolicy.HasElapsed(since, observationStamp,
                Stopwatch.Frequency, TimeSpan.FromSeconds(observationSeconds)))
                return (true, trial);
            if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return (true, trial);
            trial = _performance.Trial = new() { Id = next.Id, StartedUtc = sample.Utc };
            _lastAction = "Baseline A: " + next.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
        }
        else if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return (true, trial);
        return (false, trial);
    }
}

