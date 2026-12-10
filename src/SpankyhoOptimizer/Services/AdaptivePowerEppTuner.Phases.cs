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
        var advance = await TryAdvancePreflightPhaseAsync(plan, activeEpp, token);
        if (advance.HasValue) return advance;
        return null;
    }
}

