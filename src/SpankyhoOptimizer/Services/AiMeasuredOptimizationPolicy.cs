using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Reports strictly confirmed A/B/A results. The improvement refers to the
/// individual controlled candidate-versus-reference trial; never add those
/// deltas together as an alleged whole-machine CPU/FPS saving.
/// NativeCore-only: without the core the summary stays empty.
/// </summary>
internal static class AiMeasuredOptimizationPolicy
{
    internal readonly record struct Summary(
        int ActiveVerified,
        int ConfirmedLast7Days,
        double LatestBenefitPp,
        double LatestBenefitPercent,
        string LatestTarget,
        DateTime? LatestVerifiedUtc,
        double? LatestObservedAvailableRamBenefitMiB = null);

    // Existing health totals and A/B/A proof are derived from one journal
    // walk instead of two independent per-agent-tick enumerations.
    internal readonly record struct HealthCounts(
        int Managed, int Sleeping, int Blocked,
        int ServiceManaged, int TaskManaged, int DriverManaged);
    internal readonly record struct HealthEvaluation(Summary Measured, HealthCounts Counts);

    internal static HealthEvaluation EvaluateHealth(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items,
        DateTime nowUtc, string? previouslyFormattedTarget = null)
    {
        var evidence = new RustNativeCore.AiItemEvidence[items.Count];
        int index = 0;
        foreach (AiSystemRuntimeItemState item in items)
            evidence[index++] = RustNativeCore.ToEvidence(item);
        return EvaluateNative(evidence, nowUtc, true, previouslyFormattedTarget);
    }

    // Dictionary.ValueCollection enumerates via a struct. Preserve the
    // generic callers without boxing the enumerator on each health tick.
    internal static Summary Evaluate(
        Dictionary<string, AiSystemRuntimeItemState>.ValueCollection items,
        DateTime nowUtc)
    {
        var evidence = new RustNativeCore.AiItemEvidence[items.Count];
        int index = 0;
        foreach (AiSystemRuntimeItemState item in items)
            evidence[index++] = RustNativeCore.ToEvidence(item);
        return EvaluateNative(evidence, nowUtc, false, null).Measured;
    }

    internal static Summary Evaluate(IEnumerable<AiSystemRuntimeItemState> items,
        DateTime nowUtc)
    {
        var evidence = new List<RustNativeCore.AiItemEvidence>();
        foreach (AiSystemRuntimeItemState item in items)
            evidence.Add(RustNativeCore.ToEvidence(item));
        return EvaluateNative(evidence.ToArray(), nowUtc, false, null).Measured;
    }

    // One historical proof predicate is shared with candidate ranking.
    // A false win must never be hidden in health while being promoted to
    // shorten the next observation window.
    internal static bool CredibleHistoricalCpuProof(AiSystemRuntimeItemState item) =>
        RustNativeCore.TryAiCredibleCpuProof(
            item.LastVerifiedBenefitAbsolute, item.LastVerifiedBenefitPercent, out bool credible) &&
        credible;

    private static HealthEvaluation EvaluateNative(
        RustNativeCore.AiItemEvidence[] evidence, DateTime nowUtc,
        bool includeCounts, string? previouslyFormattedTarget)
    {
        if (RustNativeCore.TryAiMeasuredEvaluate(
                evidence, evidence.Length, nowUtc.Ticks, (byte)nowUtc.Kind,
                includeCounts, previouslyFormattedTarget, out RustNativeCore.AiMeasuredResult result))
            return new(
                new Summary(result.Active, result.Recent, result.Pp, result.Percent,
                    result.Target, result.VerifiedUtc, result.RamMiB),
                new HealthCounts(result.Managed, result.Sleeping, result.Blocked,
                    result.ManagedServices, result.ManagedTasks, result.ManagedDrivers));
        return new(new Summary(0, 0, 0, 0, string.Empty, null), default);
    }

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var service = new AiSystemRuntimeItemState("service", "DiagTrack",
            true, true, "", null, null, 2, null, true, 0, "verified",
            PerformanceVerified: true, LastVerifiedBenefitAbsolute: 0.3,
            LastBenefitVerifiedUtc: now.AddMinutes(-5),
            LastVerifiedBenefitPercent: 15,
            LastVerifiedAvailableRamBenefitMiB: 220);
        var task = new AiSystemRuntimeItemState("task", "Fixture",
            false, false, "", null, null, null, true, false, 0, "restored",
            LastVerifiedBenefitAbsolute: 0.4,
            LastBenefitVerifiedUtc: now.AddHours(-2),
            LastVerifiedBenefitPercent: 22);
        var expired = task with { Id = "Old", LastBenefitVerifiedUtc = now.AddDays(-9) };
        var corrupt = task with { Id = "NaN", LastVerifiedBenefitAbsolute = double.NaN };
        var driver = service with { Kind = "driver", Id = "Driver", LastVerifiedBenefitAbsolute = 90 };
        var blank = service with { Id = " ", LastBenefitVerifiedUtc = now };
        var invalidActive = service with { Id = "Broken", LastVerifiedBenefitAbsolute = double.NaN };
        Summary result = Evaluate(new[] { service, task, expired, corrupt, driver, blank, invalidActive }, now);

        string newJson = System.Text.Json.JsonSerializer.Serialize(service);
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(newJson);
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(newJson)!.AsObject();
        legacy.Remove("LastVerifiedBenefitPercent");
        legacy.Remove("LastVerifiedAvailableRamBenefitMiB");
        var older = System.Text.Json.JsonSerializer.Deserialize<AiSystemRuntimeItemState>(
            legacy.ToJsonString());
        if (result.ActiveVerified != 1 ||
            result.ConfirmedLast7Days != 2 ||
            result.LatestTarget != "service DiagTrack" ||
            result.LatestBenefitPp != 0.3 ||
            result.LatestBenefitPercent != 15 ||
            result.LatestObservedAvailableRamBenefitMiB != 220 ||
            roundTrip?.LastVerifiedAvailableRamBenefitMiB != 220 ||
            roundTrip?.LastVerifiedBenefitPercent != 15 ||
            older?.LastVerifiedBenefitPercent != 0 ||
            older?.LastVerifiedAvailableRamBenefitMiB != null ||
            Evaluate(Array.Empty<AiSystemRuntimeItemState>(), now).ConfirmedLast7Days != 0)
            throw new InvalidOperationException(
                "AI measured A/B/A outcome summary or JSON legacy compatibility regressed.");
        return "AI_MEASURED_BENEFIT_SMOKE_OK confirmed7d=2 activeVerified=1 " +
               "latestCpuPp=0.3 latestPercent=15 legacyJson=true " +
               "driverExcluded=true invalidExcluded=true optionalRamMiB=220 " +
               "wholeMachineSavingsNotAdded=true writes=0";
    }
}