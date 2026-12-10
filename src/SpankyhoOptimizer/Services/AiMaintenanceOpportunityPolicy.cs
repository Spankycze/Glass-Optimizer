using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Increases the frequency of safe measured background experiments and
/// favors candidates with repeatably demonstrated A/B/A benefit.
/// All actual Windows changes still use the existing allowlist, readback,
/// write-ahead journal, and three-sample A/B/A proof.
/// NativeCore-only: without the core no observation shortening, epoch credit
/// or benefit prioritization is granted.
/// </summary>
internal static partial class AiMaintenanceOpportunityPolicy
{
    internal const int StandardObservationSeconds = 180;

    internal static int ObservationSeconds(int configuredSeconds, string kind) =>
        RustNativeCore.TryAiObservationSeconds(configuredSeconds, kind, out int seconds)
            ? seconds
            : configuredSeconds <= 0 ? StandardObservationSeconds : configuredSeconds;

    internal static int CandidateObservationSeconds(
        int configuredSeconds, string kind,
        AiSystemRuntimeItemState state, DateTime nowUtc) =>
        RustNativeCore.TryAiCandidateObservationSeconds(
            configuredSeconds, kind, RustNativeCore.ToEvidence(state),
            nowUtc.Ticks, (byte)nowUtc.Kind, out int seconds)
            ? seconds
            : ObservationSeconds(configuredSeconds, kind);

    // Runtime authorization and the displayed opportunity reason MUST share
    // the Engine 2 decision. The generic context permission alone is not
    // sufficient: it can remain true during non-idle background workloads.
    internal static bool AllowsMeasuredTrial(
        AiSharedDecisionContext context, AiEngine2Decision decision) =>
        RustNativeCore.TryAiAllowsMeasuredTrial(
            (int)decision.Phase, context.AllowBackgroundMutation, context.Confidence,
            context.RealIdle, context.GameActive, (int)context.Workload, out bool allowed) && allowed;

    // A truthful reason for not attempting a Windows optimization. Unlike a
    // bare CPU threshold, it mirrors the actual opportunity gates.
    internal static string WindowStatus(
        bool enabled, bool backgroundWorkload, bool quietCpuComparable,
        bool smoothnessAllowed, bool decisionAllowed, bool pendingAba,
        bool stablePressure, bool telemetryFresh = true,
        bool recoveryPending = false, bool realIdle = true,
        string? engineReason = null) =>
        RustNativeCore.TryAiWindowStatus(
            enabled, backgroundWorkload, quietCpuComparable, smoothnessAllowed,
            decisionAllowed, pendingAba, stablePressure, telemetryFresh,
            recoveryPending, realIdle, engineReason, out int code)
            ? RustNativeCore.AiWindowStatusText(code)
            : RustNativeCore.AiWindowStatusText(11);

    internal static DateTime? NextQuietEpochStart(
        DateTime? previousStartUtc, Queue<AiBackgroundLoadSample> samples,
        bool comparable, DateTime nowUtc)
    {
        int count = samples.Count;
        var ticks = new long[count];
        var kinds = new byte[count];
        var loads = new double[count];
        int index = 0;
        foreach (AiBackgroundLoadSample sample in samples)
        {
            ticks[index] = sample.Utc.Ticks;
            kinds[index] = (byte)sample.Utc.Kind;
            loads[index] = sample.LoadPercent;
            index++;
        }
        return RustNativeCore.TryAiNextQuietEpochStart(
            previousStartUtc, ticks, kinds, loads, count, comparable,
            nowUtc.Ticks, (byte)nowUtc.Kind, out DateTime? start)
            ? start
            : null;
    }

    // The first eligible scan already has a stable, time-spaced quiet CPU
    // baseline. Credit at most 60s of that SAME uninterrupted epoch, while
    // requiring at least 30s of fresh per-target eligibility before a write.
    // A prior observation from a different quiet epoch must never carry over.
    internal static DateTime CandidateObservationStart(
        DateTime nowUtc, DateTime quietEpochStartUtc, DateTime? previousStartUtc,
        int configuredSeconds, string kind, AiSystemRuntimeItemState state) =>
        RustNativeCore.TryAiCandidateObservationStart(
            nowUtc.Ticks, (byte)nowUtc.Kind,
            quietEpochStartUtc.Ticks, (byte)quietEpochStartUtc.Kind,
            previousStartUtc, configuredSeconds, kind, RustNativeCore.ToEvidence(state),
            out long ticks, out byte kindOut)
            ? new DateTime(ticks, (DateTimeKind)kindOut)
            : nowUtc;

    internal static TimeSpan DiscoveryInterval(string kind, double lastScanMs) =>
        RustNativeCore.TryAiDiscoveryIntervalTicks(kind, lastScanMs, out long ticks)
            ? TimeSpan.FromTicks(ticks)
            : TimeSpan.FromMinutes(5);

    internal static bool HasRecentProvenBenefit(AiSystemRuntimeItemState state, DateTime nowUtc) =>
        RustNativeCore.TryAiHasRecentProvenBenefit(
            RustNativeCore.ToEvidence(state), nowUtc.Ticks, (byte)nowUtc.Kind, out bool proven) &&
        proven;

    internal static int[] OrderedIndices(
        string kind, string[] candidateIds, int rotationCursor,
        IReadOnlyDictionary<string, AiSystemRuntimeItemState> states, DateTime nowUtc)
    {
        int count = candidateIds.Length;
        if (count == 0)
            return Array.Empty<int>();
        // A single candidate has no ordering decision: skip owner-key creation
        // and the journal probe entirely.
        if (count == 1)
            return new[] { 0 };
        // Canonicalize only the two allowlisted kinds; other kinds keep the
        // rotating order inside the native core without journal evidence.
        string? ownerPrefix =
            string.Equals(kind, "service", StringComparison.OrdinalIgnoreCase) ? "service|" :
            string.Equals(kind, "task", StringComparison.OrdinalIgnoreCase) ? "task|" : null;
        var evidence = new RustNativeCore.AiItemEvidence[count];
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

    private static bool TryGetCandidateState(
        IReadOnlyDictionary<string, AiSystemRuntimeItemState> states,
        string ownerPrefix, string id, out AiSystemRuntimeItemState candidate)
    {
        // A bounded stack buffer avoids a per-candidate owner-key allocation.
        // Preserve the dictionary's own equality semantics and keep the
        // fallback for comparers without alternate span lookup support.
        if (id.Length <= 512 - ownerPrefix.Length &&
            states is Dictionary<string, AiSystemRuntimeItemState> dictionary &&
            dictionary.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup))
        {
            Span<char> key = stackalloc char[ownerPrefix.Length + id.Length];
            ownerPrefix.AsSpan().CopyTo(key);
            id.AsSpan().CopyTo(key[ownerPrefix.Length..]);
            return lookup.TryGetValue(key, out candidate!);
        }
        // Preserve custom dictionaries/comparers and unusually long IDs.
        return states.TryGetValue(string.Concat(ownerPrefix, id), out candidate!);
    }

}
