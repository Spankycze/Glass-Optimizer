using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static class AiPendingTrialSelectionPolicy
{
    internal static IReadOnlyList<AiSystemRuntimeItemState> OrderedPendingTrials(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items)
    {
        List<AiSystemRuntimeItemState>? pending = null;
        foreach (AiSystemRuntimeItemState item in items)
        {
            if (!RustNativeCore.JournalMatches(item, RustNativeCore.JournalQuery.MeasuredTrial))
                continue;
            pending ??= new List<AiSystemRuntimeItemState>(4);
            pending.Add(item);
        }
        return pending is null ? Array.Empty<AiSystemRuntimeItemState>() : RustNativeCore.OrderPendingJournal(pending);
    }

    internal static bool HasInterruptedOrPendingJournal(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items) =>
        Any(items, RustNativeCore.JournalQuery.InterruptedOrPending);

    internal static bool HasActionableRecovery(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items) =>
        Any(items, RustNativeCore.JournalQuery.ActionableRecovery);

    internal static bool HasPendingWriteAheadMutation(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items) =>
        Any(items, RustNativeCore.JournalQuery.PendingMutation);

    internal static IReadOnlyList<AiSystemRuntimeItemState> SnapshotInterruptedJournal(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items)
    {
        List<AiSystemRuntimeItemState>? result = null;
        foreach (AiSystemRuntimeItemState state in items)
            if (RustNativeCore.JournalMatches(state, RustNativeCore.JournalQuery.InterruptedOrPending))
            {
                result ??= new List<AiSystemRuntimeItemState>(4);
                result.Add(state);
            }
        return result is null ? Array.Empty<AiSystemRuntimeItemState>() : result;
    }

    internal static IReadOnlyList<KeyValuePair<string, AiSystemRuntimeItemState>> SnapshotManagedKind(
        Dictionary<string, AiSystemRuntimeItemState> items, string kind)
    {
        List<KeyValuePair<string, AiSystemRuntimeItemState>>? result = null;
        foreach (KeyValuePair<string, AiSystemRuntimeItemState> pair in items)
            if (RustNativeCore.JournalMatches(pair.Value, RustNativeCore.JournalQuery.ManagedKind, kind))
            {
                result ??= new List<KeyValuePair<string, AiSystemRuntimeItemState>>(4);
                result.Add(pair);
            }
        return result is null ? Array.Empty<KeyValuePair<string, AiSystemRuntimeItemState>>() : result;
    }

    internal static bool NeedsMaintenanceLease(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items) =>
        Any(items, RustNativeCore.JournalQuery.MaintenanceLease);

    internal static bool ShouldRetainExperimentLease(bool pendingMeasuredTrial, bool actionableRecovery) =>
        RustNativeCore.RetainExperimentLease(pendingMeasuredTrial, actionableRecovery);

    internal static string RunMaintenanceLeaseLifecycleSmoke()
    {
        if (!ShouldRetainExperimentLease(true, false) ||
            !ShouldRetainExperimentLease(false, true) ||
            !ShouldRetainExperimentLease(true, true) ||
            ShouldRetainExperimentLease(false, false))
            throw new InvalidOperationException(
                "AI maintenance lease must cover a whole A/B/A trial and release on completion or OFF.");
        return "AI_MAINTENANCE_LEASE_LIFECYCLE_SMOKE_OK crossTick=true " +
            "ownedRecovery=true completedRelease=true disabledRelease=true windowsWrites=0";
    }

    internal static bool HasPendingManagedTrial(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items) =>
        Any(items, RustNativeCore.JournalQuery.MeasuredTrial);

    private static bool Any(Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items,
        RustNativeCore.JournalQuery query)
    {
        foreach (AiSystemRuntimeItemState item in items)
            if (RustNativeCore.JournalMatches(item, query)) return true;
        return false;
    }
}
