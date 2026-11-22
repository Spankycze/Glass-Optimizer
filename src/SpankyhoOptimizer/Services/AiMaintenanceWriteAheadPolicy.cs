using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Explicit before-write ownership intent persists across agent crashes.
/// An unknown phase never authorizes reapplying an operating system change.
/// </summary>
internal static class AiMaintenanceWriteAheadPolicy
{
    internal const string ServiceStop = "service-stop";
    internal const string TaskDisable = "task-disable";
    internal const string DriverDisable = "driver-disable";

    internal static bool IsPending(AiSystemRuntimeItemState state) =>
        RustNativeCore.JournalMatches(state, RustNativeCore.JournalQuery.OwnedPending);

    // An imported/incomplete intent without confirmed AI ownership is NOT
    // permission to mutate Windows. Keep it durable for manual recovery,
    // rather than accidentally considering it a new experiment candidate.
    internal static bool IsUnownedPending(AiSystemRuntimeItemState state) =>
        RustNativeCore.JournalMatches(state, RustNativeCore.JournalQuery.UnownedPending);

    // A confirmed A/B/A win still changes Windows for a second time.
    // The same durable crash-recovery protocol as initial Candidate B MUST
    // precede this mutation. Reject stale phases or unknown originals.
    internal static AiSystemRuntimeItemState CreateReapplyIntent(
        AiSystemRuntimeItemState reference)
    {
        int decision = RustNativeCore.CreateMutationIntent(reference, true);
        if (decision == 0)
            throw new InvalidOperationException(
                "A/B/A reapply requires an owned, complete Reference A phase.");

        string mutation = decision switch
        {
            1 => ServiceStop,
            2 => TaskDisable,
            _ => throw new InvalidOperationException(
                "A/B/A reapply cannot prove the original Windows state.")
        };

        return reference with
        {
            Sleeping = true,
            VerificationPhase = "CandidateB",
            PendingMutation = mutation
        };
    }

    // Rollback may itself be a two-step Windows write (restore Start mode,
    // then start service). Persist original ownership before the FIRST write,
    // so an agent crash between those steps cannot abandon a stopped service.
    internal static AiSystemRuntimeItemState CreateRollbackIntent(
        AiSystemRuntimeItemState active)
    {
        int decision = RustNativeCore.CreateMutationIntent(active, false);
        if (decision == 0)
            throw new InvalidOperationException(
                "AI rollback intent requires exclusive managed Windows ownership.");
        string intent = decision switch
        {
            1 => ServiceStop,
            2 => TaskDisable,
            _ => throw new InvalidOperationException(
                "AI rollback intent cannot prove the original Windows setting.")
        };
        return active with { PendingMutation = intent };
    }

    internal static bool IsExpected(string kind, string? mutation) =>
        RustNativeCore.ExpectedMutation(kind, mutation);

    internal static string ServiceRecoveryState(int? original, int actualStart, bool running) =>
        RustNativeCore.RecoveryState(0, original ?? -1, actualStart, running);

    internal static string DriverRecoveryState(int? original, int actualStart) =>
        RustNativeCore.RecoveryState(1, original ?? -1, actualStart);

    internal static string? DriverRestoreReadbackReason(int? original, int currentStart) =>
        RustNativeCore.MutationReadback(0, original ?? -1, currentStart) == 0
            ? null : "AI driver original Demand Start was not restored";

    internal static string? DriverDisableReadbackReason(int currentStart) =>
        RustNativeCore.MutationReadback(1, 0, currentStart) == 0 ? null :
        "AI driver disable was not confirmed as Start=Disabled";

    internal static string TaskRecoveryState(bool? originallyEnabled, bool enabled) =>
        RustNativeCore.RecoveryState(2, originallyEnabled == true ? 1 : 0, enabled ? 1 : 0);

    internal static string RunFunctionalSmoke()
    {
        var now = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        AiSystemRuntimeItemState pending = new(
            "service", "Fixture", true, true, "", null, null, 2, null,
            true, 0, "intent", VerificationStartedUtc: now,
            PendingMutation: ServiceStop);
        string json = System.Text.Json.JsonSerializer.Serialize(pending);
        var roundtrip = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(json);
        var oldJson = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        oldJson.Remove("PendingMutation");
        var previous = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(
            oldJson.ToJsonString());
        if (!IsPending(pending) || !IsExpected("service", pending.PendingMutation) ||
            IsExpected("task", pending.PendingMutation) ||
            IsExpected("service", "unknown") ||
            IsPending(pending with { PendingMutation = "" }) ||
            roundtrip?.PendingMutation != ServiceStop ||
            previous?.PendingMutation != "" ||
            ServiceRecoveryState(2, 2, true) != "unchanged" ||
            ServiceRecoveryState(2, 2, false) != "restore" ||
            ServiceRecoveryState(2, 3, false) != "restore" ||
            ServiceRecoveryState(2, 4, false) != "external" ||
            DriverRecoveryState(3, 3) != "unchanged" ||
            DriverRecoveryState(3, 4) != "restore" ||
            DriverRecoveryState(3, 2) != "external" ||
            TaskRecoveryState(true, true) != "unchanged" ||
            TaskRecoveryState(true, false) != "restore" ||
            TaskRecoveryState(null, false) != "external")
            throw new InvalidOperationException(
                "AI write-ahead intent restart classification or legacy persistence regressed.");
        return "AI_MAINTENANCE_WRITE_AHEAD_SMOKE_OK service=true task=true driver=true " +
            "crashBeforeWrite=true crashAfterWrite=true externalOverride=true " +
            "json=true legacyDefault=true writes=0";
    }
}