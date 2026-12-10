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

    private async Task<int?> TryAdvancePreflightPhaseAsync(string? plan, int activeEpp, CancellationToken token)
    {
        if (_phase.Length == 0)
        {
            if (activeEpp != ReferenceEpp)
                return ReferenceEpp;
            // Read-only pre-admission: a stable power-mode label alone does
            // not establish that the user's foreground work is comparable.
            // These two samples are explicitly excluded from A1/B/A2.
            if (!AiEppTrialOpportunityPolicy.IsPreflightRetryDue(
                    _preflightNextStamp, Stopwatch.GetTimestamp()))
            {
                _opportunityStatus = "EPP učení: čeká na opakované stabilní vzorky práce";
                return ReferenceEpp;
            }
            try
            {
                AiSystemPerformanceSample preflight =
                    await _probe.SampleAsync(token).ConfigureAwait(false);
                if (IsSamplerBusy(preflight))
                {
                    _preflightNextStamp = AiEppTrialOpportunityPolicy.PreflightNextDeadline(
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency, SampleGap);
                    return ReferenceEpp;
                }
                string preflightBlocker = AiSystemPerformancePolicy.SampleBlocker(preflight);
                if (preflightBlocker.Length != 0)
                {
                    LogService.Info("power",
                        "EPP_ABA_PREFLIGHT_DEFER invalid read-only sample: " + preflightBlocker);
                    _preflightFirst = null;
                    TimeSpan retryDelay =
                        AiEppTrialOpportunityPolicy.FailedPreflightRetryDelay(preflight);
                    _preflightNextStamp = AiEppTrialOpportunityPolicy.PreflightNextDeadline(
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency, retryDelay);
                    _opportunityStatus = retryDelay == AiEppTrialOpportunityPolicy.PreflightSampleGap
                        ? "EPP učení: obnovuje nativní CPU čítače před dalším měřením"
                        : "EPP učení: vzorky práce nejsou porovnatelné, odloženo";
                    return ReferenceEpp;
                }
                if (_preflightFirst is null)
                {
                    _preflightFirst = preflight;
                    _preflightFirstStamp = Stopwatch.GetTimestamp();
                    _preflightNextStamp = AiEppTrialOpportunityPolicy.PreflightNextDeadline(
                        _preflightFirstStamp, Stopwatch.Frequency,
                        AiEppTrialOpportunityPolicy.PreflightSampleGap);
                    _opportunityStatus = "EPP učení: ověřuje stabilitu práce před A/B/A";
                    return ReferenceEpp;
                }
                if (!AiEppTrialOpportunityPolicy.IsMonotonicPreflightGapValid(
                        _preflightFirstStamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency) ||
                    !AiEppTrialOpportunityPolicy.ComparablePreflight(
                        _preflightFirst, preflight, monotonicGapVerified: true))
                {
                    LogService.Info("power",
                        "EPP_ABA_PREFLIGHT_DEFER foreground/workload not stable");
                    _preflightFirst = null;
                    _preflightNextStamp = AiEppTrialOpportunityPolicy.PreflightNextDeadline(
                        Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                        AiEppTrialOpportunityPolicy.UnstablePreflightCooldown);
                    _opportunityStatus = "EPP učení: změna práce nebo kolísání, odloženo";
                    return ReferenceEpp;
                }
                _preflightFirst = null;
                LogService.Info("power",
                    "EPP_ABA_PREFLIGHT_PASS 2 read-only comparable Balanced samples");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                _preflightFirst = null;
                throw;
            }
            catch (Exception ex)
            {
                _preflightFirst = null;
                _preflightNextStamp = AiEppTrialOpportunityPolicy.PreflightNextDeadline(
                    Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                    AiEppTrialOpportunityPolicy.UnstablePreflightCooldown);
                _opportunityStatus = "EPP učení: pasivní kontrola selhala, odloženo";
                LogService.Error("power", "EPP preflight read-only sampling failed", ex);
                return ReferenceEpp;
            }

            if (!AiPerformanceExperimentCoordinator.TryAcquire(LeaseOwner))
                return ReferenceEpp;
            _phase = "A1";
            _plan = plan;
            _trialStartStamp = Stopwatch.GetTimestamp();
            _lastSampleStamp = 0;
            _invalidSamples = 0;
            _phaseWindowRetries = 0;
            _trialWindowRetries = 0;
        }
        return null;
    }
}

