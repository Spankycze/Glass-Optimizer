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

    internal static bool RunFeedbackTopThreeParitySmokePhase()
    {
        DateTime now = new(2026, 10, 23, 1, 0, 0, DateTimeKind.Utc);
        static FeedbackOutcome Feedback(DateTime at) =>
            new(at, "deferred-until-next-startup", 0, AppKey: "spotify");
        var outcomes = new Dictionary<string, FeedbackOutcome>
        {
            ["startup|a"] = Feedback(now.AddMinutes(-10)),
            ["startup|b"] = Feedback(now.AddMinutes(-2)),
            ["startup|c"] = Feedback(now.AddMinutes(-1)),
            ["startup|d"] = Feedback(now.AddMinutes(-1)),
            ["startup|e"] = Feedback(now.AddMinutes(-3)),
            ["STARTUP|B"] = Feedback(now),
            ["startup|old"] = Feedback(now.AddDays(-15)),
            ["startup|future"] = Feedback(now.AddMinutes(1)),
            ["service|WinDefend"] = Feedback(now)
        };
        var journal = new Journal(new Dictionary<string, Owner>(), outcomes);
        var expected = outcomes
            .Where(x => IsValidPersistedFeedback(x.Key, x.Value) &&
                x.Value.UpdatedUtc <= now &&
                now - x.Value.UpdatedUtc <= TimeSpan.FromDays(14))
            .OrderByDescending(x => x.Value.UpdatedUtc)
            .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Take(3).ToArray();
        var actual = SelectTrustedFeedbackForUi(journal, now);
        if (actual.Length != 3 || expected.Length != actual.Length)
            return false;
        for (int i = 0; i < actual.Length; i++)
        {
            if (actual[i].Kind + "|" + actual[i].Id != expected[i].Key ||
                actual[i].AppKey != expected[i].Value.AppKey ||
                actual[i].UpdatedUtc != expected[i].Value.UpdatedUtc ||
                actual[i].Verdict != expected[i].Value.Verdict)
                return false;
        }
        if (SelectTrustedFeedbackForUi(journal, now.AddDays(15)).Length != 0 ||
            SelectTrustedFeedbackForUi(new Journal(
                new Dictionary<string, Owner>(),
                new Dictionary<string, FeedbackOutcome>()), now).Length != 0)
            return false;
        var excessive = new Dictionary<string, FeedbackOutcome>();
        for (int i = 0; i < 257; i++)
            excessive["startup|" + i.ToString(CultureInfo.InvariantCulture)] =
                Feedback(now.AddHours(-1));
        return SelectTrustedFeedbackForUi(
            new Journal(new Dictionary<string, Owner>(), excessive), now).Length == 0;
    }
}

