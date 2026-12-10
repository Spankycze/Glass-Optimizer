using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    private static BackgroundActivityState[] ReadCorePhase(CancellationToken token, bool includeDormant, ulong preferenceFlags, Def[] definitions, BackgroundActivityState[] result, int resultIndex, System.Collections.Generic.Dictionary<string, BackgroundProcessStats> processMetrics, ReadOnlySpan<int> startupTotalCounts, ReadOnlySpan<int> startupEnabledCounts)
    {
        for (int defIndex = 0; defIndex < definitions.Length; defIndex++)
        {
            token.ThrowIfCancellationRequested();
            Def def = definitions[defIndex];
            int count = 0;
            long workingSet = 0;
            double cpuSeconds = 0;

            foreach (string processName in def.Processes)
            {
                if (processMetrics.TryGetValue(processName, out BackgroundProcessStats stats))
                {
                    count += stats.Count;
                    workingSet += stats.WorkingSetBytes;
                    cpuSeconds += stats.CpuSeconds;
                }
            }

            int totalStartupMatches = startupTotalCounts[defIndex];
            int enabledStartupMatches = startupEnabledCounts[defIndex];
            BackgroundAppPreference effectivePreference =
                GetPreference(preferenceFlags, def);
            // UI never displays fully dormant/unknown entries. Exclude
            // them BEFORE allocating a record; AI deliberately keeps all
            // fixed indexed rows for its absence/presence decisions.
            if (!includeDormant && count == 0 &&
                totalStartupMatches == 0 &&
                effectivePreference == BackgroundAppPreference.Unknown)
                continue;
            result[resultIndex++] = new BackgroundActivityState(
                def.Key,
                def.Label,
                def.Processes,
                count,
                workingSet / 1048576d,
                cpuSeconds,
                effectivePreference,
                enabledStartupMatches,
                totalStartupMatches);
        }

        if (includeDormant)
        {
            // Internal AI-only presence row; never added to the UI or the
            // list of apps allowed to be automatically disabled. No List
            // capacity growth or final ToArray copy in this hot path.
            return result;
        }
        return ProjectUiStatesStable(result, resultIndex);
    }
}
