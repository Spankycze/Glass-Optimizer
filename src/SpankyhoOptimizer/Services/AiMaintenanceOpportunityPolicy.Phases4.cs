using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    internal static int[] OrderedIndicesPhase(string kind, string[] candidateIds, int rotationCursor, IReadOnlyDictionary<string, AiSystemRuntimeItemState> states, DateTime nowUtc, int count, string? ownerPrefix, RustNativeCore.AiItemEvidence[] evidence)
    {
        if (ownerPrefix is not null)
        {
            for (int i = 0; i < count; i++)
            {
                string id = candidateIds[i];
                if (!string.IsNullOrWhiteSpace(id) &&
                    TryGetCandidateState(states, ownerPrefix, id, out AiSystemRuntimeItemState candidate) &&
                    candidate is not null)
                    evidence[i] = RustNativeCore.ToEvidence(candidate);
            }
        }
        var order = new int[count];
        if (RustNativeCore.TryAiOrderedIndices(
                kind, candidateIds, count, rotationCursor, evidence,
                nowUtc.Ticks, (byte)nowUtc.Kind, order))
            return order;
        // Fail closed: without the native core no candidate is prioritized.
        for (int i = 0; i < count; i++)
            order[i] = i;
        return order;
    }
}
