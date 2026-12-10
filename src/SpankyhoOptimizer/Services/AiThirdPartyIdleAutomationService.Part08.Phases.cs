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

    private static AiThirdPartyFeedbackView[] SelectTrustedFeedbackForUiPhase(Journal? journal, DateTime now, System.Collections.Generic.KeyValuePair<string, FeedbackOutcome>[] newest, int count)
    {
        foreach (var candidate in journal.Feedback)
        {
            if (!IsValidPersistedFeedback(candidate.Key, candidate.Value))
                continue;
            bool isDeferredStartup = candidate.Value.Verdict == "deferred-until-next-startup";
            bool hasActiveStartupOwner = isDeferredStartup &&
                journal.Owned!.TryGetValue(candidate.Key, out Owner? activeOwner) &&
                activeOwner.Kind == "startup" && !activeOwner.Pending &&
                string.Equals(activeOwner.AppKey, candidate.Value.AppKey,
                    StringComparison.OrdinalIgnoreCase);
            // The optional startup can remain AI-owned across future logins.
            // Do not hide its honest "measure next startup" feedback after
            // fourteen days while the exact durable owner is still active.
            // Ordinary historical outcomes and stale completed trials still
            // expire, without any extra process/registry probe on navigation.
            bool feedbackEligible = RustNativeCore.TryThirdPartyIsUiFeedbackEligible(
                candidate.Value.UpdatedUtc, now, isDeferredStartup, hasActiveStartupOwner,
                out bool nativeEligible)
                ? nativeEligible
                : candidate.Value.UpdatedUtc <= now &&
                  (now - candidate.Value.UpdatedUtc <= TimeSpan.FromDays(14) ||
                   (isDeferredStartup && hasActiveStartupOwner));
            if (!feedbackEligible)
                continue;
            int duplicate = -1;
            for (int i = 0; i < count; i++)
            {
                if (candidate.Key.Equals(newest[i].Key,
                        StringComparison.OrdinalIgnoreCase))
                {
                    duplicate = i;
                    break;
                }
            }
            if (duplicate >= 0)
            {
                // Earlier entries win an equal-time tie, like LINQ's
                // stable OrderByDescending followed by DistinctBy.
                if (candidate.Value.UpdatedUtc <= newest[duplicate].Value.UpdatedUtc)
                    continue;
                for (int i = duplicate; i + 1 < count; i++)
                    newest[i] = newest[i + 1];
                count--;
            }
            int insert = 0;
            while (insert < count &&
                   candidate.Value.UpdatedUtc <= newest[insert].Value.UpdatedUtc)
                insert++;
            if (insert >= newest.Length) continue;
            if (count < newest.Length) count++;
            for (int i = count - 1; i > insert; i--)
                newest[i] = newest[i - 1];
            newest[insert] = candidate;
        }
        if (count == 0) return Array.Empty<AiThirdPartyFeedbackView>();
        var result = new AiThirdPartyFeedbackView[count];
        for (int i = 0; i < count; i++)
        {
            var entry = newest[i];
            int split = entry.Key.IndexOf('|');
            string kind = entry.Key[..split];
            string id = entry.Key[(split + 1)..];
            var value = entry.Value;
            result[i] = new AiThirdPartyFeedbackView(
                kind, id, value.AppKey, value.UpdatedUtc, value.Verdict,
                AiThirdPartyIdlePolicy.DescribeFeedback(value.Verdict,
                    value.Samples, value.CpuDropPercentPoints,
                    value.AvailableRamGainMiB));
        }
        return result;
    }
}
