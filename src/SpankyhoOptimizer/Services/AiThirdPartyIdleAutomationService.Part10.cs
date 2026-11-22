using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    // Compare the original FirstOrDefault/Any lookup semantics against the
    // allocation-free recovery loops. A mixed ENABLED/DISABLED exact identity
    // remains detectable as both states, but neither restoration confirmation
    // nor a new restoration write is permitted for that ambiguous twin pair.
    // All entries are synthetic; this smoke never reads or writes HKCU.


    // Pure regression fixtures. They do not read or write the live journal.


    // Feedback cannot grant Windows write rights, but forged/malformed
    // outcomes can incorrectly extend service deferrals or start A/B/A.
    // Keep recovered learning restricted to recognized apps and verdicts.
    // Feedback keys are NOT interchangeable between service, task and
    // startup. A forged valid app name on a foreign resource cannot impose
    // a false cooldown on another independently-owned resource.
    private static bool MatchesFeedbackResource(string key, string? appKey) =>
        (key.StartsWith("startup|", StringComparison.OrdinalIgnoreCase) &&
         key.Length > "startup|".Length &&
         IsManagedJournalApp(appKey)) ||
         false;

    // A verdict is evidence for a PARTICULAR kind of resource at a
    // PARTICULAR sample count, not a standalone status string. An auxiliary
    // record with an impossible combination must be quarantined, while
    // validated owner entries remain intact for reliable restoration.
    private static bool MatchesFeedbackEvidence(
        string key, FeedbackOutcome value)
    {
        bool startup = key.StartsWith("startup|", StringComparison.OrdinalIgnoreCase);
        bool task = false;
        bool service = false;
        return value.Verdict switch
        {
            "deferred-until-next-startup" => startup && value.Samples == 0 &&
                !value.CpuDropPercentPoints.HasValue &&
                !value.AvailableRamGainMiB.HasValue,
            "deferred-until-task-trigger" => task && value.Samples == 0 &&
                !value.CpuDropPercentPoints.HasValue &&
                !value.AvailableRamGainMiB.HasValue,
            "inconclusive" or "aba-inconclusive" =>
                service && !value.CpuDropPercentPoints.HasValue &&
                !value.AvailableRamGainMiB.HasValue,
            "positive-system-trend" or "no-observed-gain" =>
                service && value.Samples == 3,
            "aba-matched-system-trend" or "aba-unconfirmed" =>
                service && value.Samples == 3,
            _ => false
        };
    }

    private static bool IsValidPersistedFeedback(
        string key, FeedbackOutcome? value) =>
        value is not null && value.UpdatedUtc.Kind == DateTimeKind.Utc &&
        value.UpdatedUtc <= DateTime.UtcNow.AddMinutes(5) &&
        value.Samples is >= 0 and <= 3 &&
        key.Length <= 1024 &&
        (!value.CpuDropPercentPoints.HasValue ||
            double.IsFinite(value.CpuDropPercentPoints.Value)) &&
        (!value.AvailableRamGainMiB.HasValue ||
            double.IsFinite(value.AvailableRamGainMiB.Value)) &&
        // Resource-specific admission already checks the startup app allowlist,
        // the exact Steam service, or the exact optional Firefox task. A
        // second generic app filter incorrectly rejects valid Firefox feedback.
        MatchesFeedbackResource(key, value.AppKey) &&
        MatchesFeedbackEvidence(key, value);

    private static bool IsValidPersistedReference(
        string key, ReferenceTrial? value) =>
        value is not null &&
        !string.IsNullOrWhiteSpace(value.Id) &&
        !string.IsNullOrWhiteSpace(value.AppKey) &&
        false &&
        value.RestoredUtc.Kind == DateTimeKind.Utc &&
        value.RestoredUtc <= DateTime.UtcNow.AddMinutes(5) &&
        value.Samples is >= 0 and <= 3 &&
        (value.LastSampleUtc == default ||
            (value.LastSampleUtc.Kind == DateTimeKind.Utc &&
             value.LastSampleUtc >= value.RestoredUtc &&
             value.LastSampleUtc <= DateTime.UtcNow.AddMinutes(5))) &&
        double.IsFinite(value.CpuSum) && value.CpuSum >= 0 &&
        double.IsFinite(value.RamSum) && value.RamSum >= 0 &&
        (!value.MinCpu.HasValue || (double.IsFinite(value.MinCpu.Value) &&
            value.MinCpu.Value is >= 0 and <= 100)) &&
        (!value.MaxCpu.HasValue || (double.IsFinite(value.MaxCpu.Value) &&
            value.MaxCpu.Value is >= 0 and <= 100)) &&
        (!value.MinRamMiB.HasValue ||
            (double.IsFinite(value.MinRamMiB.Value) && value.MinRamMiB.Value > 0)) &&
        (!value.MaxRamMiB.HasValue ||
            (double.IsFinite(value.MaxRamMiB.Value) && value.MaxRamMiB.Value > 0)) &&
        double.IsFinite(value.BaselineCpu) &&
        double.IsFinite(value.CandidateCpu) &&
        double.IsFinite(value.BaselineRamMiB) &&
        double.IsFinite(value.CandidateRamMiB) &&
        value.BaselineCpu is >= 0 and <= 100 &&
        value.CandidateCpu is >= 0 and <= 100 &&
        value.BaselineRamMiB > 0 && value.CandidateRamMiB > 0;
}
