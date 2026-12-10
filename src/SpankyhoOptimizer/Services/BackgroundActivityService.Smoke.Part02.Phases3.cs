using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    private static BackgroundActivityState[] ReadCorePhase2(IReadOnlyList<StartupEntry> startup, CancellationToken token, bool includeDormant, ulong preferenceFlags, Def[] definitions, BackgroundActivityState[] result, int resultIndex)
    {
        var processMetrics = BackgroundProcessSnapshotService.Capture(
            includeDormant ? AiProcessNames : RelevantProcessNames, token,
            readResourceCounters: BackgroundProcessSnapshotService
                .ShouldReadResourceCounters(includeDormant));
        // The normal UI needs full startup scoring; AI presence snapshots
        // do not. Process each startup row ONCE, retaining only two tiny
        // per-definition counters on the stack. The previous approach kept
        // one joined search string per startup row alive through 17 complete
        // passes over that array. No token, field or source matching rules
        // change, including matches spanning adjacent joined fields.
        Span<int> startupTotalCounts = stackalloc int[definitions.Length];
        Span<int> startupEnabledCounts = stackalloc int[definitions.Length];
        if (NeedsStartupScoring(includeDormant))
            CountStartupMatches(startup, definitions,
                startupTotalCounts, startupEnabledCounts, token);
        else
        {
            // stackalloc is not guaranteed to contain zeroes. AI does
            // not scan startup entries, so explicitly reset its counters.
            startupTotalCounts.Clear();
            startupEnabledCounts.Clear();
        }

        return ReadCorePhase(token, includeDormant, preferenceFlags, definitions, result, resultIndex, processMetrics, startupTotalCounts, startupEnabledCounts);
    }
}
