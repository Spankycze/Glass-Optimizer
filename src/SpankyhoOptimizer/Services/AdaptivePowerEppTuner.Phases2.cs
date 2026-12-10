using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Bounded A/B/A learning of BALANCED-mode EPP on the existing Spankyho plan ONLY.
// No new service, timer, shell command, power scheme or reboot-only registry tweak.
internal sealed partial class AdaptivePowerEppTuner
{

    private (bool Handled, int Result, int TargetEpp) TickTrialGatePhase(string? plan, int activeEpp)
    {
        long monotonicNow = Stopwatch.GetTimestamp();
        if (!string.Equals(plan, _plan, StringComparison.OrdinalIgnoreCase) ||
            IsTrialTimeout(_trialStartStamp, monotonicNow, Stopwatch.Frequency) ||
            !AiPerformanceExperimentCoordinator.TryAcquire(LeaseOwner))
        {
            AbortTrial("plan changed, trial timed out or lease lost");
            return (true, ReferenceEpp, 0);
        }

        int targetEpp = _phase == "B" ? CandidateEpp : ReferenceEpp;
        if (activeEpp != targetEpp) return (true, targetEpp, targetEpp); // Apply first, sample next tick.
        if (!IsSampleDue(_lastSampleStamp, monotonicNow, Stopwatch.Frequency))
            return (true, targetEpp, targetEpp);
        return (false, 0, targetEpp);
    }

    private async Task<int> TickSamplePhaseAsync(string? plan, int targetEpp, CancellationToken token)
    {
        try
        {
            var sample = await _probe.SampleAsync(token).ConfigureAwait(false);
            _lastSampleStamp = Stopwatch.GetTimestamp();
            // Contention is not failed telemetry: retry later while preserving
            // the trial's original timeout and all evidence requirements.
            if (IsSamplerBusy(sample)) return targetEpp;
            if (AiSystemPerformancePolicy.SampleBlocker(sample).Length != 0)
            {
                if (++_invalidSamples >= 10)
                {
                    AbortTrial("samples not comparable");
                    return ReferenceEpp;
                }
                return targetEpp;
            }
            List<AiSystemPerformanceSample> window = _phase switch
            {
                "A1" => _baseline,
                "B" => _candidate,
                "A2" => _reference,
                _ => _baseline
            };
            window.Add(sample);
            if (window.Count < AiSystemPerformancePolicy.SamplesPerWindow) return targetEpp;

            // Repeat only predeclared statistical noise and sampling gaps,
            // within the original six-minute experiment lease. A changed
            // workload, missing/invalid CPU, or thermal risk aborts without
            // resampling a "winning" candidate selectively.
            string blocker = AiSystemPerformancePolicy.WindowBlocker(window);
            if (blocker.Length != 0)
            {
                if (AiEppWindowRetryPolicy.CanRetry(
                        blocker, _phaseWindowRetries, _trialWindowRetries))
                {
                    _phaseWindowRetries++;
                    _trialWindowRetries++;
                    window.Clear();
                    _invalidSamples = 0;
                    LogService.Info("power",
                        $"EPP_ABA_RESAMPLE phase={_phase} reason={blocker} " +
                        $"phaseAttempt={_phaseWindowRetries} total={_trialWindowRetries}");
                    return targetEpp;
                }
                AbortTrial("noisy or incomplete window: " + blocker);
                return ReferenceEpp;
            }
            _phaseWindowRetries = 0;
            if (_phase == "A1") { _phase = "B"; return CandidateEpp; }
            if (_phase == "B") { _phase = "A2"; return ReferenceEpp; }

            AiPerformanceVerdict verdict = AiSystemPerformancePolicy.Compare(_baseline, _candidate, _reference);
            if (verdict.Accepted && ThermalGuard(_baseline, _candidate, _reference))
            {
                // Never enable a newly learned EPP based on volatile memory
                // alone. A crash would erase its evidence and invalidate the
                // rollback/restart decision. Commit BEFORE publishing approval.
                var approvedEvidence = new SavedState(
                    plan, Environment.OSVersion.Version.Build, CandidateEpp,
                    DateTime.UtcNow, verdict.Reason, CurrentCpuIdentity);
                bool persisted = Store(approvedEvidence);
                if (!CanActivateCandidate(verdict.Accepted, true, persisted))
                {
                    _saved = new(plan, Environment.OSVersion.Version.Build,
                        ReferenceEpp, DateTime.UtcNow,
                        "Trial interrupted: evidence persistence failure");
                    LogService.Info("power",
                        "EPP_ABA_PERSIST_DEFER candidate rejected until evidence is durable");
                    EndTrial();
                    return ReferenceEpp;
                }
                _saved = approvedEvidence;
                LogService.Info("power", "EPP_ABA_ACCEPT " + verdict.Reason);
                EndTrial();
                return CandidateEpp;
            }
            if (IsInconclusiveVerdict(verdict))
            {
                // A different foreground/memory/reference workload does NOT
                // measure whether EPP 12 was faster. Restore reference EPP
                // and retry after a quiet opportunity, not 24h as a loss.
                _saved = new(plan, Environment.OSVersion.Version.Build,
                    ReferenceEpp, DateTime.UtcNow,
                    "Trial inconclusive: " + verdict.Reason);
                Store(_saved);
                LogService.Info("power", "EPP_ABA_INCONCLUSIVE " + verdict.Reason);
                EndTrial();
                return ReferenceEpp;
            }
            _saved = new(plan, Environment.OSVersion.Version.Build, ReferenceEpp, DateTime.UtcNow,
                verdict.Accepted ? "candidate thermal regression" : verdict.Reason);
            Store(_saved);
            LogService.Info("power", "EPP_ABA_REJECT " + _saved.Evidence);
            EndTrial();
            return ReferenceEpp;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            AbortTrial("canceled");
            return ReferenceEpp;
        }
        catch (Exception ex)
        {
            LogService.Error("power", "EPP trial failed (restoring original EPP)", ex);
            AbortTrial("failure");
            return ReferenceEpp;
        }
    }
}

