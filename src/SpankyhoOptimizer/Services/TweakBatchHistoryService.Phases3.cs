using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakBatchHistoryService
{

    internal static string RunPartialRestoreHistorySmokePhase()
    {
        var items = new[]
        {
            new TweakBatchItem("demo.a", "A", "system", Previous: true, Applied: false),
            new TweakBatchItem("demo.b", "B", "system", Previous: false, Applied: true),
            new TweakBatchItem("demo.c", "C", "system", Previous: true, Applied: false)
        };
        var batch = new TweakBatchRecord("fixture", DateTimeOffset.UtcNow, "regression", items);
        var partial = MarkBatchRestoreResults(batch, new[] { true, false, true });
        if (partial.Restored ||
            !partial.Items[0].Restored || partial.Items[1].Restored || !partial.Items[2].Restored)
            throw new InvalidOperationException(
                "Partial batch restore lost successful per-item read-back results.");

        // Expected-state projection is what Overview uses after restoration.
        bool[] expected = partial.Items.Select(item =>
            (partial.Restored || item.Restored) ? item.Previous : item.Applied).ToArray();
        if (!expected.SequenceEqual(new[] { true, true, true }))
            throw new InvalidOperationException("Overview projection ignored partially restored tweaks.");

        var complete = MarkBatchRestoreResults(partial, new[] { true, true, true });
        if (!complete.Restored || complete.Items.Any(x => !x.Restored))
            throw new InvalidOperationException("Complete batch restore did not mark every item.");

        var failed = MarkBatchRestoreResults(complete, new[] { false, false, false });
        if (failed.Restored || failed.Items.Any(x => x.Restored))
            throw new InvalidOperationException("Failed batch restore kept stale success flags.");

        bool invalidRejected = false;
        try { _ = MarkBatchRestoreResults(batch, new[] { true }); }
        catch (ArgumentException) { invalidRejected = true; }
        if (!invalidRejected)
            throw new InvalidOperationException("Restore outcomes did not match item count.");

        return "TWEAK_PARTIAL_RESTORE_HISTORY_SMOKE_OK success=2 failed=1 " +
               "perItem=true overviewProjection=true complete=true staleFlagsCleared=true " +
               "wrongCountRejected=true realTweaksApplied=0 realHistoryWrites=0";
    }
}

