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
