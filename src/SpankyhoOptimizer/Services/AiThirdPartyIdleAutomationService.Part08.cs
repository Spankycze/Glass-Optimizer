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
    // The UI is read-only, but untrusted auxiliary feedback should not
    // appear as a valid optimization result. Reuse precisely the same
    // identity validation as durable learning recovery, without disk writes.
    private static AiThirdPartyFeedbackView[] SelectTrustedFeedbackForUi(
        Journal? journal, DateTime now)
    {
        if (!HasValidOwnedJournal(journal?.Owned) ||
            journal.Feedback is null || journal.Feedback.Count is 0 or > 256)
            return Array.Empty<AiThirdPartyFeedbackView>();

        // UI shows at most three records: a stable bounded top-3 scan
        // avoids LINQ filtering, sorting up to 256 entries, DistinctBy's
        // transient HashSet and several iterators on AI navigation.
        // Keep the old ordering: newest first, equal-time ties in original
        // journal iteration order, distinct resource identity ignoring case.
        var newest = new KeyValuePair<string, FeedbackOutcome>[3];
        int count = 0;
        return SelectTrustedFeedbackForUiPhase(journal, now, newest, count);
    }

    // Stopwatch uses monotonic ticks; no wall-clock skew or fake
    // whole-system FPS/CPU savings. The per-tick path only measures time.
    internal static double ElapsedMilliseconds(long stopwatchTicks) =>
        stopwatchTicks >= 0
            ? stopwatchTicks * 1000.0 / Stopwatch.Frequency
            : 0;

    // Monotonic timing aggregation for one phase of an already-required
    // inventory read. Safe with concurrent RuntimeHost callbacks.
    private static void RecordPhaseTicks(
        ref long totalTicks, ref long maxTicks, long elapsedTicks)
    {
        if (elapsedTicks < 0) return;
        Interlocked.Add(ref totalTicks, elapsedTicks);
        long prior = Volatile.Read(ref maxTicks);
        while (elapsedTicks > prior)
        {
            long replaced = Interlocked.CompareExchange(
                ref maxTicks, elapsedTicks, prior);
            if (replaced == prior) break;
            prior = replaced;
        }
    }

    private static (double DeltaSec, double AllCoresPct) CpuIntervalUsage(
        double previousCpuSec, double currentCpuSec, double wallSeconds,
        int logicalProcessors)
    {
        if (RustNativeCore.TryThirdPartyCpuIntervalUsage(
            previousCpuSec, currentCpuSec, wallSeconds, logicalProcessors,
            out double nativeDelta, out double nativePct))
            return (nativeDelta, nativePct);
        if (!double.IsFinite(previousCpuSec) ||
            !double.IsFinite(currentCpuSec) || previousCpuSec < 0 ||
            currentCpuSec < previousCpuSec ||
            !double.IsFinite(wallSeconds) || wallSeconds <= 0 ||
            logicalProcessors <= 0)
            return (double.NaN, double.NaN);
        double delta = currentCpuSec - previousCpuSec;
        return (delta, Math.Clamp(
            100.0 * delta / (wallSeconds * logicalProcessors), 0, 100));
    }


}