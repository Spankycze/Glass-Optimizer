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

    private int? EvaluateEppTunerGuards(bool enabled, bool balancedMode, bool gameActive, bool realIdle, double cpuPercent, double? temperatureC, string? plan, bool stableBalancedMode)
    {
        LoadOnce();
        _currentPlan = plan ?? "";
        DateTime nowUtc = DateTime.UtcNow;
        bool planActive = !string.IsNullOrWhiteSpace(plan);
        bool cooldownActive = IsRetryCooldownActive(
            _saved.CheckedUtc, _saved.Evidence, nowUtc);
        _opportunityStatus = AiEppTrialOpportunityPolicy.Describe(
            enabled, balancedMode, gameActive, realIdle, cpuPercent, temperatureC,
            planActive, stableBalancedMode, cooldownActive, _phase.Length != 0);
        if (RustNativeCore.EppOpportunity(1, enabled, balancedMode, gameActive, realIdle,
                cpuPercent, temperatureC, planActive, stableBalancedMode, cooldownActive, _phase.Length != 0) != 1)
        {
            _preflightFirst = null;
            if (_phase.Length != 0)
            {
                // A closed gate only pauses the trial. Short mode/CPU excursions
                // are normal on a workstation, and the whole attempt stays bounded
                // by TrialLimit, so a paused trial can never hold the exclusive
                // lease longer than a running one. Any spacing break this causes
                // inside the current window is judged by the native comparability
                // rule, which resamples the phase within its retry budget.
                return ReferenceEpp;
            }
            AbortTrial("workload/mode/temperature changed");
            return ReferenceEpp;
        }

        // A persisted gain is scoped to the same Spankyho scheme and Windows build.
        // Never auto-apply an unverified or user-supplied numeric value.
        bool approved = IsApproved(_saved, plan, Environment.OSVersion.Version.Build);
        if (_phase.Length == 0 && approved)
        {
            _preflightFirst = null;
            _opportunityStatus = "EPP učení: dříve ověřený kandidát EPP 12 je aktivní";
            return CandidateEpp;
        }
        // Interrupted by normal user activity is not a measured rejection.
        // Retry after a bounded 20-minute quiet opportunity rather than
        // being locked out for 24 hours by a single foreground switch.
        // Native failure still has a longer bounded retry; actual completed
        // A/B/A rejections and approvals keep the 24-hour policy.
        if (_phase.Length == 0 && cooldownActive)
        {
            _preflightFirst = null;
            return ReferenceEpp;
        }

        // Short Balanced entries are common while compiling/browsing. Avoid
        // acquiring the exclusive lease and touching EPP until the current
        // Balanced mode has really survived a 15-second observation window.
        if (_phase.Length == 0 && !stableBalancedMode)
        {
            _preflightFirst = null;
            return ReferenceEpp;
        }
        return null;
    }

    private async Task<int?> TryAdvanceEppPhaseAsync(string? plan, int activeEpp, CancellationToken token)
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

