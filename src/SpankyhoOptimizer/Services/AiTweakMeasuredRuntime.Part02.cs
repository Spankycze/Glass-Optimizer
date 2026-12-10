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
    private async Task EvaluateMeasuredSafeAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, bool realIdle,
        double load, bool gameActive, AiSystemPerformanceSample? supplied, CancellationToken token)
    {
        try { await EvaluateMeasuredAsync(config, defs, realIdle, load, gameActive, supplied, token).ConfigureAwait(false); }
        catch (Exception ex)
        {
            _lastError = ex.GetBaseException().Message;
            using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await EndMeasuredTrialAsync(defs, "Failed/interrupted trial: " + _lastError, recovery.Token).ConfigureAwait(false); }
            catch (Exception rollback)
            {
                _lastError += "; recovery pending: " + rollback.GetBaseException().Message;
                if (_performance.Trial != null) _performance.Trial.Phase = "Recovery";
                _performance.LastEvidence = _lastError;
                try { await SavePerformanceAsync(recovery.Token).ConfigureAwait(false); }
                catch (Exception persistence)
                {
                    _lastError += "; recovery state persistence failed: " + persistence.GetBaseException().Message;
                    LogService.Error("ai-system", "AI measured recovery state persistence failed", persistence);
                }
            }
            finally { if (_performance.Trial?.Phase == "Recovery" || _performance.Trial == null) AiPerformanceExperimentCoordinator.Release("system-tweaks"); }
            if (ex is OperationCanceledException) throw;
        }
    }

    private async Task EvaluateMeasuredAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, bool realIdle,
        double load, bool gameActive, AiSystemPerformanceSample? supplied, CancellationToken token)
    {
        await LoadPerformanceAsync(token).ConfigureAwait(false);
        if (_performance.Trial == null) AiPerformanceExperimentCoordinator.Release("system-tweaks");
        if (_performance.Trial != null)
        {
            var activeTarget = defs.FirstOrDefault(t => SameTweakId(t.Id, _performance.Trial.Id));
            if (activeTarget != null && AiAutomaticMutationGuard.IsProtectedManualSection(activeTarget))
            {
                if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return;
                await EndMeasuredTrialAsync(defs, "Protected manual section; trial retired", token).ConfigureAwait(false);
                return;
            }
        }
        if (!_performanceInitialized)
        {
            _performanceInitialized = true;
            if (_performance.Trial != null)
            {
                if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return;
                await EndMeasuredTrialAsync(defs, "Interrupted trial recovered after restart; original restored", token).ConfigureAwait(false);
                return;
            }
        }
        if (_performance.Trial?.Phase == "Recovery")
        {
            if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return;
            await EndMeasuredTrialAsync(defs, "Pending recovery restored original", token).ConfigureAwait(false);
            return;
        }
        // User-protected sections are manual-only. Retire any previously accepted AI ownership.
        foreach (var previous in _owned.Values.Where(x => x.Managed).ToArray())
        {
            var protectedTarget = defs.FirstOrDefault(t => SameTweakId(t.Id, previous.Id) && SameOwnedTarget(t, previous.Target));
            if (protectedTarget == null || !AiAutomaticMutationGuard.IsProtectedManualSection(protectedTarget))
                continue;
            await RestoreOwnedAsync(protectedTarget, previous, token).ConfigureAwait(false);
            _performance.LastEvidence = "Protected manual section restored: " + protectedTarget.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
            return;
        }

        // Upgrade from613: policy changes without measured evidence are rolled back before experiments.
        var unproven = _owned.Values.FirstOrDefault(x => x.Managed && !x.Reason.StartsWith("Measured accepted", StringComparison.Ordinal)
            && (_performance.Trial == null || !SameTweakId(_performance.Trial.Id, x.Id)));
        if (unproven != null)
        {
            var t = defs.FirstOrDefault(x => SameTweakId(x.Id, unproven.Id) && SameOwnedTarget(x, unproven.Target));
            if (t == null) { _lastError = "Unproven original target missing: " + unproven.Id; return; }
            await RestoreOwnedAsync(t, unproven, token).ConfigureAwait(false);
            _performance.LastEvidence = "Unmeasured613 policy restored: " + t.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
            return;
        }
        foreach (var accepted in _owned.Values.Where(x => x.Managed && x.Reason.StartsWith("Measured accepted", StringComparison.Ordinal)).Take(4).ToArray())
        {
            var target = defs.FirstOrDefault(t => SameTweakId(t.Id, accepted.Id) && SameOwnedTarget(t, accepted.Target));
            if (target != null && await _backend.CaptureAsync(target, token).ConfigureAwait(false) != accepted.Applied)
                await PreserveOverrideAsync(accepted, token).ConfigureAwait(false);
        }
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
            return;
        }
        var trial = _performance.Trial;
        if (trial == null)
        {
            if (DateTime.UtcNow < _cooldown) return;
            var next = defs.FirstOrDefault(t => !AiAutomaticMutationGuard.IsProtectedManualSection(t) &&
                AiTweakRuntimePolicy.DeferredReason(t).Length == 0 &&
                _backend.DeferredReason(t).Length == 0 && AiSystemPerformancePolicy.CandidateDeferredReason(t, sample.ActiveComponents).Length == 0 &&
                (!_owned.TryGetValue(t.Id, out var own) || (!own.Managed && !own.Suppressed)) &&
                !_performance.History.Any(h => SameTweakId(h.Id, t.Id)));
            if (next == null) { _performance.LastEvidence = "No applicable observable performance candidate"; return; }
            if (await _backend.IsEnabledAsync(next, token).ConfigureAwait(false)) return;
            long observationStamp = Stopwatch.GetTimestamp();
            if (!_observed.TryGetValue(next.Id, out var since))
                _observed[next.Id] = since = observationStamp;
            int observationSeconds = RustNativeCore.TryClampAiTweakObservationSeconds(config.ObservationSeconds, out int nativeObsSeconds)
                ? nativeObsSeconds
                : Math.Clamp(config.ObservationSeconds > 0 ? config.ObservationSeconds : 180, 0, 3600);
            if (!AiTweakMonotonicTimingPolicy.HasElapsed(since, observationStamp,
                Stopwatch.Frequency, TimeSpan.FromSeconds(observationSeconds)))
                return;
            if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return;
            trial = _performance.Trial = new() { Id = next.Id, StartedUtc = sample.Utc };
            _lastAction = "Baseline A: " + next.Id;
            await SavePerformanceAsync(token).ConfigureAwait(false);
        }
        else if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks")) return;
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

    private async Task ApplyMeasuredOwnedAsync(TweakDefinition tweak, Ownership owned, CancellationToken token)
    {
        if (await _backend.CaptureAsync(tweak, token).ConfigureAwait(false) != owned.Original)
            throw new InvalidOperationException("Original changed before candidate apply");
        // Baseline/observation can span minutes; a user may disable the AI
        // scope long after the trial was admitted. Re-read the live scope at
        // the final native-write boundary, never before ownership recovery.
        token.ThrowIfCancellationRequested();
        RequireLiveTweakWriteScope();
        await EnsureOwnershipJournalUnchangedAsync(token).ConfigureAwait(false);
        await _backend.ApplyAsync(tweak, owned.BackupId, token).ConfigureAwait(false);
        if (await _backend.CaptureAsync(tweak, token).ConfigureAwait(false) != owned.Applied)
            throw new InvalidOperationException("Measured tweak read-back failed");
    }

    private async Task EndMeasuredTrialAsync(TweakDefinition[] defs, string evidence, CancellationToken token)
    {
        await LoadPerformanceAsync(token).ConfigureAwait(false);
        var trial = _performance.Trial;
        if (trial == null) return;
        if (!AiPerformanceExperimentCoordinator.TryAcquire("system-tweaks"))
            throw new InvalidOperationException("Experiment recovery waits for network experiment");
        if (!_owned.TryGetValue(trial.Id, out var owned))
        {
            // Baseline A has not made a native change. Every subsequent
            // phase must have durable owner evidence, including the reference
            // phase where an earlier restore may have been interrupted. A
            // missing journal row is not proof that Windows was restored.
            if (trial.Phase != "Baseline A")
                throw new InvalidDataException(
                    "Measured AI trial has no durable tweak owner; restore cannot be confirmed: " + trial.Id);
        }
        else
        {
            var tweak = defs.FirstOrDefault(t => SameTweakId(t.Id, owned.Id) && SameOwnedTarget(t, owned.Target));
            if (tweak == null) throw new InvalidOperationException("Recovery target missing: " + owned.Id);
            if (owned.Managed)
                await RestoreOwnedAsync(tweak, owned, token).ConfigureAwait(false);
            else if (trial.Phase != "Baseline A")
            {
                // A prior restore may have finished its native write and
                // journal update before the phase snapshot was saved.
                // Verify Windows rather than treating Managed=false as
                // unconditional proof of successful rollback.
                string current = await _backend.CaptureAsync(tweak, token).ConfigureAwait(false);
                if (current == owned.Applied && current != owned.Original)
                    throw new InvalidDataException(
                        "Measured AI trial still has applied value but no active restore owner: " + trial.Id);
                if (current != owned.Original)
                    await PreserveOverrideAsync(owned, token).ConfigureAwait(false);
            }
        }
        CompleteMeasuredTrial("Rejected/inconclusive", evidence, 0);
        _lastAction = "Trial closed after ownership read-back: " + trial.Id;
        await SavePerformanceAsync(token).ConfigureAwait(false);
    }

    private void CompleteMeasuredTrial(string verdict, string evidence, double improvement)
    {
        var trial = _performance.Trial!;
        _performance.History.Add(new(DateTime.UtcNow, trial.Id, verdict, evidence, improvement,
            trial.Baseline.ToArray(), trial.Candidate.ToArray(), trial.Reference.ToArray()));
        int trimCount = RustNativeCore.TryGetAiTweakHistoryTrimCount(_performance.History.Count, out int nativeTrim)
            ? nativeTrim
            : (_performance.History.Count > 32 ? _performance.History.Count - 32 : 0);
        if (trimCount > 0) _performance.History.RemoveRange(0, trimCount);
        _performance.LastEvidence = evidence;
        _performance.Trial = null;
        AiPerformanceExperimentCoordinator.Release("system-tweaks");
    }
}
