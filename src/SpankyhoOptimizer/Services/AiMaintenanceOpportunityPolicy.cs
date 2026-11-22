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
internal static class AiMaintenanceOpportunityPolicy
{
    internal const int StandardObservationSeconds = 180;
    internal const double MinimumProvenBenefit = 0.20;
    internal static readonly TimeSpan ProvenBenefitLifetime = TimeSpan.FromDays(7);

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

    internal static string RunFunctionalSmoke()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var samples = new Queue<AiBackgroundLoadSample>();
        for (int i = 0; i < 4; i++)
            AiBackgroundPerformancePolicy.AddSample(
                samples, comparable: true, 1.5 + i * 0.05, now.AddSeconds(i * 40));
        // Live four-sample median is allocation-free and matches even/odd semantics.
        if (Math.Abs(AiBackgroundPerformancePolicy.MedianLoad(samples) - 1.575) > 0.00001 ||
            !double.IsNaN(AiBackgroundPerformancePolicy.MedianLoad(new Queue<AiBackgroundLoadSample>())))
            throw new InvalidOperationException("Quiet CPU median calculation regressed.");
        bool stableEarlier = AiBackgroundPerformancePolicy.HasStableMeasuredPressure(samples);
        var less = new Queue<AiBackgroundLoadSample>(samples);
        less.Dequeue();
        if (!stableEarlier || AiBackgroundPerformancePolicy.HasStableMeasuredPressure(less))
            throw new InvalidOperationException("Faster quiet background window lost stable/noisy evidence.");

        // The actual workload classifier may identify stable work done by
        // a background process while the user is not technically idle.
        // Do not reject that 3-5% CPU evidence; NEVER grant this to an
        // interactive, unknown or gaming workload.
        AiWorkloadClass classified = AiWorkloadContextPolicy.Classify(
            false, false, "chrome", "SearchIndexer", 4.2, 4.4);
        if (AiWorkloadContextPolicy.Classify(false, false, null, "SearchIndexer", 38, 42)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, null, null, 0, 2)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, true, null, null, 0, 2)
                != AiWorkloadClass.Idle ||
            AiWorkloadContextPolicy.Classify(true, false, null, null, 0, 30)
                != AiWorkloadClass.Game)
            throw new InvalidOperationException("Unknown foreground must not imply idle/background automation.");
        if (AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", double.NaN, 4)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", 5, double.NaN)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", -1, 4)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", 5, 101)
                != AiWorkloadClass.Unknown)
            throw new InvalidOperationException("Invalid CPU telemetry permitted AI background trial.");
        if (AiWorkloadContextPolicy.Classify(false, false, "Editor.exe-helper", "Editor-helper", 4, 4)
                != AiWorkloadClass.Background ||
            AiWorkloadContextPolicy.Classify(false, false, "Editor.EXE", "Editor", 4, 4)
                != AiWorkloadClass.Interactive)
            throw new InvalidOperationException("Process identity normalization confused embedded .exe with suffix.");
        AiSharedDecisionContext unknown = AiSharedDecisionContextService.Update(
            AiWorkloadClass.Unknown, false, false, 40, null, now);
        if (unknown.Confidence != 0 || unknown.AllowBackgroundMutation ||
            unknown.Reason != "unknown workload")
            throw new InvalidOperationException("Unknown AI workload reported actionable confidence.");
        var backgroundEvidence = new Queue<AiBackgroundLoadSample>();
        for (int i = 0; i < 4; i++)
        {
            double cpu = 3.8 + i * 0.1;
            AiBackgroundPerformancePolicy.AddSample(backgroundEvidence,
                AiBackgroundPerformancePolicy.IsComparableQuietSample(
                    false, false, cpu, classified),
                cpu, now.AddSeconds(i * 40));
        }
        if (classified != AiWorkloadClass.Background ||
            !AiBackgroundPerformancePolicy.HasStableMeasuredPressure(backgroundEvidence) ||
            !AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(false, false, 4.5) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Interactive) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Unknown) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                true, false, 4.5, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 5.1, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, double.NaN, AiWorkloadClass.Background) ||
            WindowStatus(true, true, true, true, true, false, true)
                != "READY: safe measurable background candidate scan" ||
            WindowStatus(true, true, true, true, true, false, true, false)
                != "WAIT: fresh CPU/workload telemetry" ||
            WindowStatus(false, true, true, true, true, false, true, false)
                != "OFF: AI disabled" ||
            !WindowStatus(true, false, true, true, true, false, true).StartsWith("ACTIVE:", StringComparison.Ordinal) ||
            !WindowStatus(true, true, true, false, true, false, true).Contains("recovery") ||
            !WindowStatus(true, true, true, true, true, false, false).Contains("baseline") ||
            !WindowStatus(true, true, true, true, true, true, true).StartsWith("VERIFY:", StringComparison.Ordinal) ||
            !WindowStatus(false, true, true, true, true, false, true).StartsWith("OFF:", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Workload-aware 3-5% background opportunities or truthful gate reasons regressed.");

        var noise = new Queue<AiBackgroundLoadSample>();
        foreach ((int seconds, double load) in new[] { (0, 0.8), (40, 0.9), (80, 1.0), (120, 3.4) })
            AiBackgroundPerformancePolicy.AddSample(noise, true, load, now.AddSeconds(seconds));
        if (AiBackgroundPerformancePolicy.HasStableMeasuredPressure(noise) ||
            ObservationSeconds(180, "service") != 120 ||
            ObservationSeconds(180, "task") != 90 ||
            ObservationSeconds(180, "driver") != 180 ||
            ObservationSeconds(240, "task") != 240 ||
            DiscoveryInterval("service", 5) != TimeSpan.FromSeconds(30) ||
            DiscoveryInterval("task", 5) != TimeSpan.FromSeconds(45) ||
            DiscoveryInterval("service", 10) != TimeSpan.FromSeconds(60) ||
            DiscoveryInterval("task", 10) != TimeSpan.FromSeconds(90) ||
            DiscoveryInterval("task", 70) != TimeSpan.FromMinutes(3) ||
            DiscoveryInterval("service", -1) != TimeSpan.FromMinutes(2) ||
            DiscoveryInterval("task", double.NaN) != TimeSpan.FromMinutes(3))
            throw new InvalidOperationException("AI opportunity policy exceeded conservative scan limits.");

        string[] ids = { "A", "B", "C" };
        var oldWin = new AiSystemRuntimeItemState("service", "B", false, false, "", null,
            null, null, null, false, 0, "verified",
            LastVerifiedBenefitAbsolute: 0.35, LastBenefitVerifiedUtc: now.AddDays(-1));
        var states = new Dictionary<string, AiSystemRuntimeItemState> {
            ["service|B"] = oldWin
        };
        if (OrderedIndices("service", Array.Empty<string>(), 0, states, now).Length != 0)
            throw new InvalidOperationException("Empty candidates incorrectly scheduled.");
        int[] mismatched = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|B"] = oldWin with { Kind = "task" }
            }, now);
        if (mismatched[0] != 2)
            throw new InvalidOperationException("Wrong-kind historic trial was prioritized.");
        int[] prioritized = OrderedIndices("service", ids, 2, states, now);
        var memoryWin = oldWin with { Id = "A", LastVerifiedBenefitAbsolute = 0.33,
            LastVerifiedAvailableRamBenefitMiB = 220 };
        var tieStates = new Dictionary<string, AiSystemRuntimeItemState>(states)
        {
            ["service|A"] = memoryWin
        };
        int[] memoryTie = OrderedIndices("service", ids, 2, tieStates, now);
        int[] chainedRam = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(tieStates)
            {
                ["service|C"] = memoryWin with {
                    Id = "C", LastVerifiedBenefitAbsolute = 0.29,
                    LastVerifiedAvailableRamBenefitMiB = 900 }
            }, now);
        int[] staleRam = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(states)
            {
                ["service|A"] = memoryWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }
            }, now);
        int[] weakerCpu = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState>(states)
            {
                ["service|A"] = memoryWin with { LastVerifiedBenefitAbsolute = 0.23 }
            }, now);
        // AI learning: a fresh, repeatable 0.33pp win beats an almost equal
        // but five-day-old 0.35pp win with a much larger RAM observation.
        var newerProof = memoryWin with {
            LastVerifiedBenefitAbsolute = 0.33,
            LastVerifiedAvailableRamBenefitMiB = null,
            LastBenefitVerifiedUtc = now.AddHours(-2)
        };
        var olderBigRam = oldWin with {
            LastBenefitVerifiedUtc = now.AddDays(-5),
            LastVerifiedAvailableRamBenefitMiB = 900
        };
        int[] freshest = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof, ["service|B"] = olderBigRam
            }, now);
        // Prior recovery is weaker learning evidence than zero rollbacks,
        // even when the absolute CPU savings are nearly identical.
        int[] repeatable = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = memoryWin with { LastVerifiedAvailableRamBenefitMiB = null },
                ["service|B"] = oldWin with { Rollbacks = 1,
                    LastVerifiedAvailableRamBenefitMiB = 900 }
            }, now);
        // A substantial observed CPU difference (>0.05pp) still dominates:
        // do not let recency or a favorable rollback count erase the delta.
        int[] clearCpuWin = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof with { LastVerifiedBenefitAbsolute = 0.23 },
                ["service|B"] = olderBigRam with { Rollbacks = 1 }
            }, now);
        // Rounded whole days were too coarse: the older 20-hour CPU proof
        // must not outrank the 1-hour proof just because of its larger RAM.
        int[] hourlyFresh = OrderedIndices("service", ids, 2,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|A"] = newerProof with { LastBenefitVerifiedUtc = now.AddHours(-1) },
                ["service|B"] = olderBigRam with { LastBenefitVerifiedUtc = now.AddHours(-20) }
            }, now);
        // Explore never-failed service/task candidates ahead of known
        // no-benefit A/B/A trials after their cooldown, but keep every ID.
        // Original rotating order for cursor 1: B,C,D,A.
        string[] exploreIds = { "A", "B", "C", "D" };
        var failedServiceStates = new Dictionary<string, AiSystemRuntimeItemState> {
            ["service|B"] = oldWin with { FailedBenefitTrials = 2, LastBenefitVerifiedUtc = null },
            ["service|D"] = oldWin with { Id = "D", FailedBenefitTrials = 1,
                LastBenefitVerifiedUtc = null }
        };
        int[] exploreOrder = OrderedIndices("service", exploreIds, 1, failedServiceStates, now);
        int[] exploreTaskOrder = OrderedIndices("task", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["task|B"] = failedServiceStates["service|B"] with { Kind = "task" },
                ["task|D"] = failedServiceStates["service|D"] with { Kind = "task" }
            }, now);
        int[] equalFailures = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState>(failedServiceStates) {
                ["service|B"] = failedServiceStates["service|B"] with { FailedBenefitTrials = 1 }
            }, now);
        int[] winnerAndExplore = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState>(failedServiceStates) {
                ["service|C"] = oldWin with { Id = "C",
                    LastBenefitVerifiedUtc = now.AddHours(-1) }
            }, now);
        int[] foreignHistory = OrderedIndices("service", exploreIds, 1,
            new Dictionary<string, AiSystemRuntimeItemState> {
                ["service|B"] = failedServiceStates["service|B"] with { Kind = "task" },
                ["service|D"] = failedServiceStates["service|D"] with { Id = "other" }
            }, now);
        if (hourlyFresh[0] != 0 ||
            !exploreOrder.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !exploreTaskOrder.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !equalFailures.AsSpan().SequenceEqual(new[] { 2, 0, 1, 3 }) ||
            !winnerAndExplore.AsSpan().SequenceEqual(new[] { 2, 0, 3, 1 }) ||
            !foreignHistory.AsSpan().SequenceEqual(new[] { 1, 2, 3, 0 }) ||
            freshest[0] != 0 || repeatable[0] != 0 || clearCpuWin[0] != 1 ||
            memoryTie[0] != 0 || chainedRam[0] != 0 ||
            staleRam[0] != 1 || weakerCpu[0] != 1 ||
            prioritized.Length != 3 || prioritized[0] != 1 ||
            prioritized[1] == prioritized[2] ||
            !HasRecentProvenBenefit(oldWin, now) ||
            CandidateObservationSeconds(180, "service", oldWin, now) != 75 ||
            CandidateObservationSeconds(180, "task", oldWin with { Kind = "task" }, now) != 60 ||
            CandidateObservationSeconds(180, "service", oldWin with {
                LastBenefitVerifiedUtc = now.AddDays(-2) }, now) != 90 ||
            CandidateObservationSeconds(180, "service", oldWin with {
                LastBenefitVerifiedUtc = now.AddDays(-5) }, now) != 105 ||
            CandidateObservationSeconds(180, "task", oldWin with {
                Kind = "task", LastBenefitVerifiedUtc = now.AddDays(-2) }, now) != 70 ||
            CandidateObservationSeconds(180, "task", oldWin with {
                Kind = "task", LastBenefitVerifiedUtc = now.AddDays(-5) }, now) != 80 ||
            CandidateObservationSeconds(180, "task", oldWin, now) != 90 ||
            CandidateObservationSeconds(240, "task", oldWin, now) != 240 ||
            CandidateObservationSeconds(180, "driver", oldWin, now) != 180 ||
            CandidateObservationSeconds(180, "service",
                oldWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }, now) != 120 ||
            HasRecentProvenBenefit(oldWin with { LastBenefitVerifiedUtc = now.AddDays(-8) }, now) ||
            HasRecentProvenBenefit(oldWin with { FailedBenefitTrials = 2 }, now) ||
            HasRecentProvenBenefit(oldWin with { Id = " " }, now) ||
            HasRecentProvenBenefit(oldWin with { LastVerifiedBenefitAbsolute = double.PositiveInfinity }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc = now.AddHours(2) }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc =
                DateTime.SpecifyKind(now.AddHours(-1), DateTimeKind.Unspecified) }, now) ||
            HasRecentProvenBenefit(oldWin with { CooldownUntilUtc =
                DateTime.SpecifyKind(now.AddHours(-1), DateTimeKind.Local) }, now))
            throw new InvalidOperationException(
                $"AI learned benefit priority ignored cooldown or starved targets: " +
                $"memoryTie={memoryTie[0]} chainedRam={chainedRam[0]} staleRam={staleRam[0]} " +
                $"weakerCpu={weakerCpu[0]} prioritized=[{string.Join(',', prioritized)}] " +
                $"serviceObs={CandidateObservationSeconds(180, "service", oldWin, now)} " +
                $"taskObs={CandidateObservationSeconds(180, "task", oldWin with { Kind = "task" }, now)} " +
                $"mismatchTaskObs={CandidateObservationSeconds(180, "task", oldWin, now)}");

        // A stable quiet epoch can contribute limited observation time to
        // a newly seen candidate, but each target needs fresh eligibility.
        DateTime quietStarted = now.AddMinutes(-2);
        var epochSamples = new Queue<AiBackgroundLoadSample>();
        AiBackgroundPerformancePolicy.AddSample(epochSamples, true, 1.3, quietStarted);
        DateTime? epoch = NextQuietEpochStart(null, epochSamples, true, quietStarted);
        AiBackgroundPerformancePolicy.AddSample(epochSamples, true, 1.35,
            quietStarted.AddSeconds(30));
        DateTime? unchanged = NextQuietEpochStart(epoch, epochSamples, true,
            quietStarted.AddSeconds(30));
        var freshEpoch = new Queue<AiBackgroundLoadSample>();
        AiBackgroundPerformancePolicy.AddSample(freshEpoch, true, 1.4, now);
        DateTime? afterGap = NextQuietEpochStart(unchanged, freshEpoch, true, now);
        // Proven task observation must use a task-owned history record; a
        // service win is deliberately ineligible for the shortened task path.
        var provenTask = oldWin with { Kind = "task" };
        DateTime taskReady = CandidateObservationStart(now, quietStarted, null,
            180, "task", provenTask);
        DateTime serviceReady = CandidateObservationStart(now, quietStarted, null,
            180, "service", oldWin);
        if (epoch != quietStarted || unchanged != quietStarted ||
            afterGap != now ||
            NextQuietEpochStart(afterGap, freshEpoch, false, now) != null ||
            NextQuietEpochStart(epoch, epochSamples, true,
                DateTime.SpecifyKind(now, DateTimeKind.Unspecified)) != null ||
            NextQuietEpochStart(DateTime.SpecifyKind(quietStarted, DateTimeKind.Local),
                epochSamples, true, now) != now ||
            CandidateObservationStart(now, quietStarted, null, 180, "service",
                oldWin) != now.AddSeconds(-45) ||
            taskReady != now.AddSeconds(-30) ||
            serviceReady != now.AddSeconds(-45) ||
            CandidateObservationStart(now, quietStarted, taskReady, 180, "task",
                provenTask) != taskReady ||
            CandidateObservationStart(now, quietStarted,
                DateTime.SpecifyKind(taskReady, DateTimeKind.Unspecified), 180,
                "task", provenTask) != now.AddSeconds(-30) ||
            CandidateObservationStart(now, quietStarted,
                DateTime.SpecifyKind(taskReady, DateTimeKind.Local), 180,
                "task", provenTask) != now.AddSeconds(-30) ||
            CandidateObservationStart(now, now.AddSeconds(-10), taskReady, 180,
                "task", provenTask) != now.AddSeconds(-10) ||
            CandidateObservationStart(now, quietStarted, now.AddDays(-1), 180,
                "task", provenTask) != taskReady ||
            CandidateObservationStart(now, quietStarted, null, 240, "task",
                oldWin) != now ||
            CandidateObservationStart(now, now.AddMinutes(1), null, 180,
                "task", oldWin) != now ||
            CandidateObservationStart(now, DateTime.SpecifyKind(quietStarted, DateTimeKind.Unspecified),
                null, 180, "task", provenTask) != now ||
            CandidateObservationStart(now, DateTime.SpecifyKind(quietStarted, DateTimeKind.Local),
                null, 180, "service", oldWin) != now ||
            CandidateObservationStart(DateTime.SpecifyKind(now, DateTimeKind.Unspecified),
                quietStarted, null, 180, "task", provenTask).Kind != DateTimeKind.Unspecified)
            throw new InvalidOperationException(
                "AI quiet-epoch observation credit crossed a gap or skipped fresh eligibility.");

        return "AI_ACTIVE_OPPORTUNITY_SMOKE_OK quietSamples=4 quietWindow=2m " +
            "taskObservation=90s serviceObservation=120s fasterDiscovery=true " +
            "provenBenefitPriority=true comparableRamTieBreaker=true " +
            "freshEvidencePreferred=true hourlyRecency=true rollbackHistoryLearned=true " +
            "failedTrialsDeprioritized=true explorationRotationPreserved=true " +
            "cpuBandPreserved=true adaptiveEvidenceAge1d3d7d=true " +
            "provenRetrialService75sTask60s=true " +
            "quietEpochCreditBounded=true interruptedQuietResets=true " +
            "customSettingsKept=true noRelaxedAba=true writes=0";
    }
}