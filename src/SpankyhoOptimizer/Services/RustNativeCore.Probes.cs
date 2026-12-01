using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryAiOrderedIndices(
        string? kind, string?[] ids, int count, int rotationCursor,
        AiItemEvidence[] evidence, long nowTicks, byte nowKind, int[] order)
    {
        if (count is < 0 or > 4096 || ids.Length != count ||
            evidence.Length != count || order.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            // Empty managed arrays may marshal as NULL; native skips them at
            // count 0 but a valid pointer keeps the slice contract explicit.
            string?[] nativeIds = count == 0 ? new string?[1] : ids;
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_ordered_indices(
                    kind, nativeIds, (uint)count, rotationCursor, nativeEvs,
                    nowTicks, nowKind, order) != 0)
                return false;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIndexAt(int cursor, int offset, int count, out int index)
    {
        index = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            index = spanky_ai_index_at(cursor, offset, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextCursor(int cursor, int count, out int next)
    {
        next = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_cursor(cursor, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextFailureCount(int current, out int next)
    {
        next = current >= 3 ? 3 : Math.Max(0, current);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_failure_count(current);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRetryCooldownTicks(int failureCount, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_retry_cooldown_ticks(failureCount);
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRollbacksAfterRestore(int previous, bool externallyNeeded, out int rollbacks)
    {
        rollbacks = Math.Max(0, previous);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_rollbacks_after_restore(previous, (byte)(externallyNeeded ? 1 : 0));
            if (result < 0) return false;
            rollbacks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRestoreCooldownTicks(int rollbackCount, bool externallyNeeded, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_restore_cooldown_ticks(rollbackCount, (byte)(externallyNeeded ? 1 : 0));
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiShouldDeferForCooldown(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool defer)
    {
        defer = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_should_defer_for_cooldown(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            defer = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsMeasuredNoBenefit(
        bool ready, bool accepted, string? reason, out bool noBenefit)
    {
        noBenefit = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_measured_no_benefit(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), reason);
            if (result is < 0 or > 1) return false;
            noBenefit = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiAfterRestoreEvidence(
        bool externallyNeeded, double abs, double percent,
        double? ramMiB, DateTime? proofUtc,
        out double outAbs, out double outPercent, out double? outRam, out DateTime? outProof)
    {
        outAbs = abs; outPercent = percent; outRam = ramMiB; outProof = proofUtc;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(proofUtc, out long proofTicks, out byte proofKind);
        try
        {
            if (spanky_ai_after_restore_evidence(
                    (byte)(externallyNeeded ? 1 : 0), abs, percent,
                    (byte)(ramMiB.HasValue ? 1 : 0), ramMiB ?? 0,
                    (byte)(proofUtc.HasValue ? 1 : 0), proofTicks, proofKind,
                    out double newAbs, out double newPercent, out byte newRamPresent,
                    out double newRam, out byte newProofPresent, out long newProofTicks,
                    out byte newProofKind) != 0)
                return false;
            outAbs = newAbs; outPercent = newPercent;
            outRam = newRamPresent != 0 ? newRam : null;
            outProof = DecodeDateTime(newProofPresent, newProofTicks, newProofKind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiBlockedClassify(string? reason, out int category)
    {
        category = 4;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_blocked_classify(reason);
            if (result is < 0 or > 4) return false;
            category = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRequiresManualRecovery(string? reason, out bool required)
    {
        required = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_requires_manual_recovery(reason);
            if (result is < 0 or > 1) return false;
            required = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsPassiveObservation(AiItemEvidence evidence, out bool passive)
    {
        passive = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_passive_observation(ref evidence);
            if (result is < 0 or > 1) return false;
            passive = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCountsAsBlocked(AiItemEvidence evidence, out bool blocked)
    {
        blocked = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_counts_as_blocked(ref evidence);
            if (result is < 0 or > 1) return false;
            blocked = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiBlockedCount(
        AiItemEvidence[] evidence, int count,
        out int protectedItems, out int unavailable, out int other,
        out int observed, out int recentlyUsed, out int candidates, out int unreadable)
    {
        protectedItems = 0; unavailable = 0; other = 0;
        observed = 0; recentlyUsed = 0; candidates = 0; unreadable = 0;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_blocked_count(
                    nativeEvs, (uint)count, out int prot, out int unav, out int oth,
                    out int obs, out int recent, out int cand, out int unread) != 0)
                return false;
            protectedItems = prot; unavailable = unav; other = oth;
            observed = obs; recentlyUsed = recent; candidates = cand; unreadable = unread;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasRecentDemand(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool demand)
    {
        demand = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_recent_demand(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            demand = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLastConfirmedUse(
        DateTime? priorUtc, int currentUsage, long nowTicks, byte nowKind, out DateTime? use)
    {
        use = priorUtc;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(priorUtc, out long priorTicks, out byte priorKind);
        try
        {
            if (spanky_ai_last_confirmed_use(
                    (byte)(priorUtc.HasValue ? 1 : 0), priorTicks, priorKind, currentUsage,
                    nowTicks, nowKind, out byte present, out long ticks, out byte kind) != 0)
                return false;
            use = DecodeDateTime(present, ticks, kind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiEffectiveUsage(
        int currentUsage, DateTime? lastUsedUtc, long nowTicks, byte nowKind, out int usage)
    {
        usage = currentUsage;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(lastUsedUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_effective_usage(
                currentUsage, (byte)(lastUsedUtc.HasValue ? 1 : 0), lastTicks, lastKind,
                nowTicks, nowKind);
            if (result is < 0 or > 2) return false;
            usage = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationWasRecentlyActivated(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, bool running, long nowTicks, byte nowKind, out bool activated)
    {
        activated = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_was_recently_activated(
                (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                samples, (byte)(wasRunning ? 1 : 0), (byte)(running ? 1 : 0), nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            activated = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationWasRecentlyStarted(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, int liveStatus, long nowTicks, byte nowKind, out bool started)
    {
        started = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_was_recently_started(
                (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                samples, (byte)(wasRunning ? 1 : 0), liveStatus, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            started = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationNext(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, byte nowKind, bool running,
        out long outFirstTicks, out byte outFirstKind, out long outLastTicks, out byte outLastKind,
        out int outSamples, out bool outWasRunning)
    {
        outFirstTicks = nowTicks; outFirstKind = nowKind;
        outLastTicks = nowTicks; outLastKind = nowKind;
        outSamples = 1; outWasRunning = running;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_observation_next(
                    (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                    samples, (byte)(wasRunning ? 1 : 0), nowTicks, nowKind, (byte)(running ? 1 : 0),
                    out long first, out byte firstKindOut, out long last, out byte lastKindOut,
                    out int samplesOut, out byte wasRunningOut) != 0)
                return false;
            if (firstKindOut > 2 || lastKindOut > 2) return false;
            outFirstTicks = first; outFirstKind = firstKindOut;
            outLastTicks = last; outLastKind = lastKindOut;
            outSamples = samplesOut; outWasRunning = wasRunningOut != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasLongStoppedObservation(
        long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, out bool longStopped)
    {
        longStopped = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_long_stopped_observation(
                firstTicks, firstKind, lastTicks, lastKind, samples,
                (byte)(wasRunning ? 1 : 0), nowTicks);
            if (result is < 0 or > 1) return false;
            longStopped = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeDue(
        DateTime? lastProbeUtc, long nowTicks, byte nowKind, out bool due)
    {
        due = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(lastProbeUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_probe_due(
                (byte)(lastProbeUtc.HasValue ? 1 : 0), lastTicks, lastKind, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            due = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeMustRefresh(
        bool deviceProbeDue, bool prevPresent, long prevFirstTicks, long prevLastTicks,
        int prevSamples, bool prevWasRunning,
        long nextFirstTicks, long nextLastTicks, int nextSamples, bool nextWasRunning,
        out bool refresh)
    {
        refresh = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_probe_must_refresh(
                (byte)(deviceProbeDue ? 1 : 0), (byte)(prevPresent ? 1 : 0),
                prevFirstTicks, prevLastTicks, prevSamples, (byte)(prevWasRunning ? 1 : 0),
                nextFirstTicks, nextLastTicks, nextSamples, (byte)(nextWasRunning ? 1 : 0));
            if (result is < 0 or > 1) return false;
            refresh = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCredibleRamBenefit(double? value, out bool credible)
    {
        credible = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_credible_ram_benefit(
                (byte)(value.HasValue ? 1 : 0), value ?? 0);
            if (result is < 0 or > 1) return false;
            credible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiSampleMeanConsistent(
        double mean, int count, double minimum, double maximum, out bool consistent)
    {
        consistent = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_sample_mean_consistent(mean, count, minimum, maximum);
            if (result is < 0 or > 1) return false;
            consistent = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPassiveRamEvaluate(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double benefitMiB, out int reason)
    {
        confirmed = false; benefitMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_evaluate(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double benefit, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 5) return false;
            confirmed = confirmedOut != 0; benefitMiB = benefit; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPassiveRamRegression(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double lostMiB, out int reason)
    {
        confirmed = false; lostMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_regression(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double lost, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 3) return false;
            confirmed = confirmedOut != 0; lostMiB = lost; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRamOutweighsCpu(
        bool ready, bool accepted, bool regressionConfirmed, out bool outweighs)
    {
        outweighs = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_ram_outweighs_cpu(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), (byte)(regressionConfirmed ? 1 : 0));
            if (result is < 0 or > 1) return false;
            outweighs = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiDangerousAfterApplying(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak, long nowTicks, byte nowKind,
        out bool dangerous)
    {
        dangerous = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_dangerous_after_applying(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam, state,
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            dangerous = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiFreshAvailableMiB(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state, bool gameActive,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak,
        DateTime? previousSampleUtc, DateTime? phaseStartedUtc,
        long nowTicks, byte nowKind, out double? mib)
    {
        mib = null;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(previousSampleUtc, out long prevTicks, out byte prevKind);
        EncodeDateTime(phaseStartedUtc, out long phaseTicks, out byte phaseKind);
        try
        {
            int result = spanky_ai_fresh_available_mib(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam,
                state, (byte)(gameActive ? 1 : 0),
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak,
                (byte)(previousSampleUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                (byte)(phaseStartedUtc.HasValue ? 1 : 0), phaseTicks, phaseKind,
                nowTicks, nowKind, out double value);
            if (result is < 0 or > 1) return false;
            if (result == 1) mib = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCredibleCpuProof(double abs, double percent, out bool credible)
    {
        credible = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_credible_cpu_proof(abs, percent);
            if (result is < 0 or > 1) return false;
            credible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal readonly record struct AiMeasuredResult(
        int Active, int Recent, double Pp, double Percent,
        string Target, bool TargetReuse, DateTime? VerifiedUtc, double? RamMiB,
        int Managed, int Sleeping, int Blocked,
        int ManagedServices, int ManagedTasks, int ManagedDrivers);

    internal static bool TryAiMeasuredEvaluate(
        AiItemEvidence[] evidence, int count, long nowTicks, byte nowKind,
        bool includeCounts, string? previousTarget, out AiMeasuredResult result)
    {
        result = default;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            byte[] targetBuffer = new byte[16384];
            if (spanky_ai_measured_evaluate(
                    nativeEvs, (uint)count, nowTicks, nowKind, (byte)(includeCounts ? 1 : 0),
                    previousTarget, out int active, out int recent, out double pp, out double percent,
                    out byte reuse, targetBuffer, (uint)(targetBuffer.Length / 2), out uint targetLen,
                    out byte datePresent, out long dateTicks, out byte dateKind,
                    out byte ramPresent, out double ram,
                    out int managed, out int sleeping, out int blocked,
                    out int managedServices, out int managedTasks, out int managedDrivers) != 0)
                return false;
            string target = reuse != 0
                ? previousTarget ?? string.Empty
                : Encoding.Unicode.GetString(targetBuffer, 0, (int)targetLen * 2);
            result = new AiMeasuredResult(
                active, recent, pp, percent, target, reuse != 0,
                DecodeDateTime(datePresent, dateTicks, dateKind),
                ramPresent != 0 ? ram : null,
                managed, sleeping, blocked, managedServices, managedTasks, managedDrivers);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiWorkloadResolve(
        bool statusPresent, long updatedTicks, byte updatedKind, bool gameActive,
        string? workload, bool statusRealIdle, int foregroundPid, long foregroundHwnd,
        string? foregroundProcess, double topCpuPercent, long cpuObservedTicks, byte cpuObservedKind,
        bool realIdle, double loadPercent, long nowTicks, byte nowKind, out int resolved)
    {
        resolved = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_workload_resolve(
                    (byte)(statusPresent ? 1 : 0), updatedTicks, updatedKind,
                    (byte)(gameActive ? 1 : 0), workload, (byte)(statusRealIdle ? 1 : 0),
                    foregroundPid, foregroundHwnd, foregroundProcess, topCpuPercent,
                    cpuObservedTicks, cpuObservedKind, (byte)(realIdle ? 1 : 0), loadPercent,
                    nowTicks, nowKind, out int workloadOut) != 0)
                return false;
            resolved = workloadOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Display texts shared with native ai_maintenance.rs window-status codes.
    internal static string AiWindowStatusText(int code) => code switch
    {
        0 => "OFF: AI disabled",
        1 => "RECOVER: interrupted AI changes",
        2 => "VERIFY: current A/B/A trial",
        3 => "WAIT: fresh CPU/workload telemetry",
        4 => "ACTIVE: foreground monitoring; changes protected",
        5 => "WAIT: quiet CPU evidence",
        6 => "WAIT: memory/CPU/disk recovery",
        7 => "ACTIVE: background monitoring; changes protected",
        8 => "WAIT: another performance experiment",
        9 => "WAIT: fresh trustworthy AI decision",
        10 => "WAIT: AI self-health telemetry",
        12 => "WAIT: stable 2-minute baseline",
        13 => "READY: safe measurable background candidate scan",
        _ => "WAIT: workload confidence",
    };

    internal static string AiRamEvaluateReasonText(int code) => code switch
    {
        1 => "invalid or arithmetically impossible memory-sample mean",
        2 => "physical-memory samples vary too much",
        3 => "restored reference RAM did not recover",
        4 => "physical-memory difference is not conclusive",
        5 => "observed available physical RAM in this A/B/A trial (not permanently freed RAM)",
        _ => "missing, duplicate or invalid physical-memory snapshots",
    };

    internal static string AiRamRegressionReasonText(int code) => code switch
    {
        1 => "unstable or non-restored RAM evidence",
        2 => "no confirmed material RAM regression",
        3 => "candidate has substantially less available physical RAM than restored reference",
        _ => "incomplete RAM evidence",
    };

    public static bool IsAvailable
    {
        get
        {
            if (_available.HasValue) return _available.Value;
            try { _available = spanky_native_version() >= 0x000D0700; }
            catch (DllNotFoundException) { _available = false; }
            catch (EntryPointNotFoundException) { _available = false; }
            catch (BadImageFormatException) { _available = false; }
            return _available.Value;
        }
    }

    // The loaded native module cannot change ABI during this process.
    public static uint Version => IsAvailable ? _version ??= spanky_native_version() : 0;

    public static bool TryGetActivePowerScheme(out Guid guid)
    {
        guid = default;
        if (!IsAvailable) return false;
        try { return spanky_get_active_power_scheme(out guid) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static int _activeSchemeNameHint = 4 * 1024;

    public static bool TryGetActivePowerSchemeName(out string name)
    {
        name = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_active_power_scheme_name_utf8,
                    ref _activeSchemeNameHint, 64 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            if (text.Length == 0 || text.Contains('\t') || text.Contains('\n')) return false;
            name = text;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetActivePowerScheme(Guid guid)
    {
        if (!IsAvailable) return false;
        try { return spanky_set_active_power_scheme(ref guid) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryReadAcPowerValueIndex(
        Guid scheme, Guid subgroup, Guid setting, out uint value)
    {
        value = 0;
        if (!IsAvailable) return false;
        try { return spanky_read_ac_power_value_index(ref scheme, ref subgroup, ref setting, out value) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The mutating entry points arrived together in ABI 0x000D2600. An older core
    // simply keeps the tool path it always used, so no call site needs a version
    // test of its own.
    private const uint MutationAbi = 0x000D2600;

    /// Writes the AC value index of one setting of one scheme, the API behind
    /// `powercfg /setacvalueindex`. `code` is the HRESULT; the caller still reads
    /// the value back, exactly as it did after the tool ran.
    public static bool TryWriteAcPowerValueIndex(
        Guid scheme, Guid subgroup, Guid setting, uint value, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_write_ac_power_value_index(ref scheme, ref subgroup, ref setting, value);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Writes against the active scheme, which is the only thing the alias
    /// `SCHEME_CURRENT` selects.
    public static bool TryWriteActiveSchemeAcValueIndex(
        Guid subgroup, Guid setting, uint value, out int code)
    {
        code = 0;
        if (!TryGetActivePowerScheme(out Guid scheme)) return false;
        return TryWriteAcPowerValueIndex(scheme, subgroup, setting, value, out code);
    }

    /// Creates a copy of a power scheme and reports its new GUID, the API behind
    /// `powercfg /duplicatescheme`.
    public static bool TryDuplicatePowerScheme(Guid source, out Guid created, out int code)
    {
        created = Guid.Empty;
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_duplicate_power_scheme(ref source, out created);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a power scheme, the API behind `powercfg /delete`. Windows refuses
    /// the active scheme, so the caller activates its replacement first.
    public static bool TryDeletePowerScheme(Guid guid, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_power_scheme(ref guid);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Empties the DNS resolver cache, the whole of what `ipconfig /flushdns`
    /// does, without a process and without a localized message to parse.
    public static bool TryFlushDnsCache(out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_flush_dns_cache();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetTcpGlobalState(out int rss, out int autoTuning, out int ecn)
    {
        rss = -1;
        autoTuning = -1;
        ecn = -1;
        if (!IsAvailable || Version < TcpGlobalAbi) return false;
        try
        {
            int result = spanky_get_tcp_global_state(out rss, out autoTuning, out ecn);
            return result == 0 && rss is >= 0 and <= 1 &&
                   autoTuning is >= 0 and <= 4 && ecn is >= 0 and <= 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryGetFirewallState(out int activeProfiles, out int enabledMask)
    {
        activeProfiles = 0;
        enabledMask = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            uint nativeMask;
            int result = spanky_get_firewall_state(out activeProfiles, out nativeMask);
            if (result != 0 || (activeProfiles & ~7) != 0 || nativeMask > 7) return false;
            enabledMask = (int)nativeMask;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetFirewallAllProfiles(bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            code = spanky_set_firewall_all_profiles(enabled ? 1 : 0);
            return code == 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Registers or replaces a task from an XML definition, the call behind
    /// `schtasks /Create /F /TN <name> /XML <file>`. A parent folder that needs
    /// elevation answers with an HRESULT and the caller runs the tool instead.
    public static bool TryRegisterTaskFromXml(string name, string xml, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_register_task_from_xml(name, xml);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a task, the call behind `schtasks /Delete /TN <name> /F`. The code
    /// is returned so a caller can tell an absent task from a refused read.
    public static bool TryDeleteTask(string name, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_task(name);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Reads whether a task is registered and whether it is enabled without a COM
    /// apartment or a scheduler session. False means no verdict, so the caller
    /// keeps its own path; a registered task with `enabled == false` is an answer.
    public static bool TryGetTaskState(string name, out bool registered, out bool enabled)
    {
        registered = false;
        enabled = false;
        if (!IsAvailable || Version < MutationAbi || string.IsNullOrWhiteSpace(name)) return false;
        int flags;
        try
        {
            flags = spanky_get_task_state(name);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        if (flags < 0) return false;
        registered = (flags & 1) != 0;
        enabled = (flags & 2) != 0;
        return true;
    }

    // Arrived alone, after the rest of the mutating set, so it carries its own
    // floor instead of raising MutationAbi and disabling those older calls
    // against the library that shipped with them.
    private const uint TaskEnableAbi = 0x000D2700;

    /// Enables or disables one scheduled task through the same scheduler property
    /// `schtasks /Change /Enable` writes. `code` is the HRESULT, with
    /// `SCHED_E_NOT_FOUND` reported as a refusal rather than success.
    public static bool TrySetTaskEnabled(string name, bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < TaskEnableAbi || string.IsNullOrWhiteSpace(name)) return false;
        try
        {
            code = spanky_set_task_enabled(name, enabled ? 1 : 0);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The batched runtime read arrived after the enabling write, so it carries its
    // own floor instead of raising TaskEnableAbi above the core that shipped with it.
    private const uint TaskRuntimeAbi = 0x000D2800;
    private const int TaskRuntimeRowBytes = 24;

    /// <summary>
    /// Reads Enabled, the running state and both scheduler run times for a batch of
    /// task paths through one `Schedule.Service` connection, caching each folder the
    /// first time it is addressed. `status` is zero for a task that answered and the
    /// raw HRESULT for one that did not, so the caller keeps its own
    /// absent-versus-refused predicate; `nextDate` and `lastDate` are the OLE `DATE`
    /// values unchanged, which is what the COM binder handed the managed reader.
    /// A null answer means no verdict at all: an older core, an unusable batch or a
    /// scheduler the native reader could not reach.
    /// </summary>
    public static IReadOnlyList<(int Status, bool Enabled, bool Running, double NextDate, double LastDate)>?
        TryGetTaskRuntimeBatch(IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskRuntimeAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = Marshal.AllocHGlobal(encoded.Count);
        nint rows = Marshal.AllocHGlobal(paths.Count * TaskRuntimeRowBytes);
        try
        {
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            if (spanky_get_task_runtime_list(
                    names, encoded.Count / 2, paths.Count, rows,
                    paths.Count * TaskRuntimeRowBytes) != 0)
                return null;
            var result = new List<(int, bool, bool, double, double)>(paths.Count);
            for (int index = 0; index < paths.Count; index++)
            {
                nint row = rows + index * TaskRuntimeRowBytes;
                int flags = Marshal.ReadInt32(row, 4);
                result.Add((
                    Marshal.ReadInt32(row, 0),
                    (flags & 1) != 0,
                    (flags & 2) != 0,
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 8)),
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 16))));
            }
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            Marshal.FreeHGlobal(names);
            Marshal.FreeHGlobal(rows);
        }
    }

    // The XML read shipped with the same batch as the runtime rows, so it needs a
    // floor of its own for a core that answers one and not the other.
    private const uint TaskXmlAbi = 0x000D2900;
    private const int MaxTaskXmlBytes = 1024 * 1024;
    private static int _taskXmlHint = 16 * 1024;

    /// <summary>
    /// Reads one task definition through the typed `IRegisteredTask::Xml` slot, so a
    /// guard or restore comparison no longer needs a `schtasks` process or a COM
    /// binder lookup. The definition travels as UTF-16 and is handed back unchanged.
    /// A true result is an answer: `xml` set, or `hresult` carrying the scheduler's
    /// own refusal, which the caller classifies with its existing
    /// absent-versus-unreadable predicate. False means no verdict, so the caller must
    /// still run its managed COM path instead of reading an empty result as absence.
    /// </summary>
    public static bool TryGetTaskXml(string path, out int hresult, out string? xml)
    {
        hresult = 0;
        xml = null;
        if (!IsAvailable || Version < TaskXmlAbi ||
            string.IsNullOrEmpty(path) || path.Length > 260)
            return false;

        nint status = Marshal.AllocHGlobal(4);
        nint buffer = 0;
        long required = 0;
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                long capacity = attempt == 0 ? _taskXmlHint : required;
                if (capacity <= 0 || capacity > MaxTaskXmlBytes) return false;
                buffer = Marshal.AllocHGlobal((int)capacity);
                Marshal.WriteInt32(status, -1);
                nint written = spanky_get_task_xml_utf16(
                    path, buffer, (nuint)capacity, status);
                int code = Marshal.ReadInt32(status);
                if (code != 0)
                {
                    hresult = code;
                    return true;
                }
                if (written < -1)
                {
                    required = -written;
                    if (required > _taskXmlHint) _taskXmlHint = (int)required;
                    Marshal.FreeHGlobal(buffer);
                    buffer = 0;
                    continue;
                }
                if (written < 0 || (written & 1) != 0) return false;
                // `written` counts bytes; the definition itself never holds a NUL,
                // so the whole length is the string the scheduler returned.
                xml = Marshal.PtrToStringUni(buffer, (int)(written / 2));
                return true;
            }
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(status);
        }
    }

    // The batched definition read shipped after the single-name one, so it carries
    // its own floor instead of raising TaskXmlAbi above a core that answers only one.
    private const uint TaskXmlBatchAbi = 0x000D2A00;
    private const int TaskXmlRowHeaderBytes = 8;
    private const int MaxTaskXmlBatchBytes = 16 * 1024 * 1024;
    // Not a scheduler HRESULT: the native reader marks a name it will not judge.
    private const int TaskXmlRowNoVerdict = 0x4000_0001;
    private static int _taskXmlBatchHint = 64 * 1024;

    /// <summary>
    /// Reads a batch of task definitions over one `Schedule.Service` connection,
    /// caching each folder the first time it is addressed. The guard reads a Logon
    /// and a Boot definition back to back and re-checks both before every
    /// destructive step, so each pair used to pay two full scheduler handshakes.
    /// `hresult` is the scheduler's own refusal for a name it would not read and
    /// `noVerdict` marks a name this reader will not judge, which the caller reads
    /// on its own; a null answer means the whole batch has no verdict.
    /// </summary>
    public static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlBatch(
        IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskXmlBatchAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = Marshal.AllocHGlobal(encoded.Count);
        nint rows = 0;
        long required = 0;
        try
        {
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int capacity = attempt == 0 ? _taskXmlBatchHint : (int)required;
                if (capacity <= 0 || capacity > MaxTaskXmlBatchBytes) return null;
                rows = Marshal.AllocHGlobal(capacity);
                int code = spanky_get_task_xml_batch_utf16(
                    names, encoded.Count / 2, paths.Count, rows, capacity);
                if (code < -1)
                {
                    required = -code;
                    if (required > _taskXmlBatchHint) _taskXmlBatchHint = (int)required;
                    Marshal.FreeHGlobal(rows);
                    rows = 0;
                    continue;
                }
                if (code != 0) return null;

                var result = new (int, string?, bool)[paths.Count];
                int at = 0;
                for (int index = 0; index < paths.Count; index++)
                {
                    if (at + TaskXmlRowHeaderBytes > capacity) return null;
                    int status = Marshal.ReadInt32(rows, at);
                    int length = Marshal.ReadInt32(rows, at + 4);
                    if (length < 0 || (length & 1) != 0 || length > MaxTaskXmlBytes ||
                        at + TaskXmlRowHeaderBytes + length > capacity)
                        return null;
                    at += TaskXmlRowHeaderBytes;
                    if (status == 0)
                    {
                        result[index] = (0, Marshal.PtrToStringUni(rows + at, length / 2), false);
                    }
                    else
                    {
                        result[index] = (status, null, status == TaskXmlRowNoVerdict);
                    }
                    at += length;
                }
                return result;
            }
            return null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (rows != 0) Marshal.FreeHGlobal(rows);
            Marshal.FreeHGlobal(names);
        }
    }

    // The checked enable batch is the first native call that both writes a task
    // state and reverses one it applied, so it carries its own floor.
    private const uint TaskEnableBatchAbi = 0x000D2C00;
    private const int TaskEnableRowBytes = 12;

    /// <summary>
    /// Applies a batch of <c>Enabled</c> changes through one scheduler connection and
    /// answers what the managed enable loop does with each item: applied, already in
    /// the requested state and therefore never written, absent, refused with its
    /// HRESULT, written but not confirmed, cancelled at that item, or a change the
    /// rollback could not re-open. Rows stop where the batch stopped and rollback
    /// rows follow in the order the managed rollback loop reports them, so the caller
    /// rebuilds its error list unchanged. A null answer is no verdict at all — an
    /// older core, an unusable batch or a scheduler the native reader could not
    /// reach — which leaves the managed COM path to raise its own exception.
    /// </summary>
    internal static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledBatchChecked(
        IReadOnlyList<(string Path, bool Enabled)> changes,
        CancellationToken token)
    {
        if (!IsAvailable || Version < TaskEnableBatchAbi || changes is not { Count: > 0 } ||
            changes.Count > 4096)
            return null;

        var encoded = new List<byte>();
        var wanted = new int[changes.Count];
        for (int index = 0; index < changes.Count; index++)
        {
            (string path, bool enabled) = changes[index];
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
            wanted[index] = enabled ? 1 : 0;
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        byte[] names = encoded.ToArray();
        var cancelBox = new int[1];
        GCHandle namesHandle = GCHandle.Alloc(names, GCHandleType.Pinned);
        GCHandle wantedHandle = GCHandle.Alloc(wanted, GCHandleType.Pinned);
        GCHandle cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        int capacity = changes.Count * TaskEnableRowBytes * 2;
        nint rows = Marshal.AllocHGlobal(capacity);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            int written = spanky_set_task_enabled_checked(
                namesHandle.AddrOfPinnedObject(), names.Length / 2, changes.Count,
                wantedHandle.AddrOfPinnedObject(), cancelHandle.AddrOfPinnedObject(),
                rows, (nuint)capacity);
            // Zero rows cannot describe a batch, and a negative answer is either an
            // argument the native side will not judge or an unreachable scheduler.
            if (written <= 0) return null;
            var verdicts = new List<(int, int, int)>(written);
            for (int row = 0; row < written; row++)
            {
                nint at = rows + row * TaskEnableRowBytes;
                verdicts.Add((
                    Marshal.ReadInt32(at, 0),
                    Marshal.ReadInt32(at, 4),
                    Marshal.ReadInt32(at, 8)));
            }
            return verdicts;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            registration.Dispose();
            if (namesHandle.IsAllocated) namesHandle.Free();
            if (wantedHandle.IsAllocated) wantedHandle.Free();
            if (cancelHandle.IsAllocated) cancelHandle.Free();
            Marshal.FreeHGlobal(rows);
        }
    }

    /// Reads a native UTF-8 snapshot in a single pass. A zero-capacity query
    /// builds the whole snapshot and throws it away, so the size remembered from
    /// an earlier read is offered first; only a too-small guess costs a rerun.
    private static bool TryReadUtf8Snapshot(
        Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        nint capacity = hintBytes;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (capacity <= 0 || capacity > maxBytes) return false;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                // A negative answer is always the exact size required, never a
                // partial copy, so a too-small guess can be retried once.
                nint written = read(buffer, (nuint)capacity);
                // `-1` is the exports' own "no verdict" code; `0` is a valid
                // empty payload and must not be mistaken for a failed read.
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxBytes) return false;
                    // Only ever grow the guess: shrinking it would make a second
                    // consumer of the same export pay for another rerun.
                    if (needed > hintBytes) hintBytes = (int)needed;
                    capacity = (nint)needed;
                    continue;
                }
                if (written < 0) return false;
                payload = new byte[(int)written];
                if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return false;
    }

    // Initial buffer guesses for the snapshot reads above; a read that outgrows
    // its guess remembers the exact size instead of probing for it.
    private static int _powerSchemeSnapshotHint = 4 * 1024;
    private static int _serviceStatusSnapshotHint = 64 * 1024;
    private static int _serviceStatusQueryHint = 1024;
    private static int _shellHandlerRowsHint = 4 * 1024;
    private static int _contextMenuHandlersHint = 4 * 1024;
    private static int _powerShellModuleVersionsHint = 1024;
    private static int _autoServiceRowsHint = 4 * 1024;
    private static int _driverStatusSnapshotHint = 32 * 1024;
    private static int _fixedVolumeSnapshotHint = 4 * 1024;
    private static int _fixedVolumeMetadataHint = 4 * 1024;
    private static int _physicalDiskSnapshotHint = 8 * 1024;
    private static int _smbiosMemoryInventoryHint = 4 * 1024;
    private static int _networkAdapterSnapshotHint = 8 * 1024;
    private static int _systemRestoreRecordsHint = 4 * 1024;
    private static int _optionalFeatureStatesHint = 32 * 1024;
    private static int _mtuAdapterSnapshotHint = 16 * 1024;
    private static int _presentDevicesHint = 64 * 1024;
    private static int _usbHidDeviceCandidatesHint = 16 * 1024;
    private static int _disconnectedUsbHidHint = 8 * 1024;
    private static int _eventLogChannelsHint = 64 * 1024;
    private static int _windowsUpdateErrorsHint = 4 * 1024;
    private static int _powerAliasRowsHint = 4 * 1024;
    // The live upstream document carries a few hundred resolvers, so the rows
    // it produces are well past a megabyte only if something is wrong.
    private static int _dnsUpstreamRowsHint = 32 * 1024;
    private static int _disconnectedDevicesHint = 64 * 1024;
    private static int _driverInventoryHint = 128 * 1024;
    private static int _deviceInventoryHint = 8 * 1024;
    private static int _serviceRegistryHint = 4 * 1024;
    private static int _serviceCatalogHint = 64 * 1024;
    private static int _directoryUsageHint = 4 * 1024;
    private const int NtfsCompressionRowBytes = 256;
    private static int _taskInventoryHint = 128 * 1024;
    private static int _registryKeyValuesHint = 16 * 1024;
    private static int _registryValueHint = 4 * 1024;
    private static int _registryValuesHint = 1024;
    private static int _audioEndpointIdsHint = 4 * 1024;
    private static int _installedAppRowsHint = 256 * 1024;
    private static int _installedPackageHint = 4 * 1024;
    private static int _installedAppLogoHint = 4 * 1024;
    private static int _indirectStringHint = 1024;
    private static int _powerLabelHint = 64;
    private static int _interruptPolicyLabelHint = 64;
    private static int _interruptDeviceGroupHint = 64;
    private static int _versionInfoHint = 4 * 1024;
    private static int _pnpCoverageHint = 128 * 1024;
    private static int _inventoryHealthCountsHint = 256;
    private static int _netAdapterCimHint = 4 * 1024;
    private static int _serviceDependentsHint = 4 * 1024;
    // Process snapshots differ per column mode, so each keeps its own size.
    private static int _processSnapshotHint = 64 * 1024;
    private static int _processCpuSnapshotHint = 64 * 1024;
    private static int _processUsageSnapshotHint = 64 * 1024;
    private static int _topWorkingSetSnapshotHint = 64 * 1024;
    private static int _namedProcessAggregateHint = 64 * 1024;
    private static int _namedProcessIdsHint = 64 * 1024;

    internal static IReadOnlyList<(Guid Guid, bool Active, string Name)>? TryGetPowerSchemeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_power_scheme_snapshot_utf8, ref _powerSchemeSnapshotHint,
                    4 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n')) return null;
            var result = new List<(Guid, bool, string)>();
            var seen = new HashSet<Guid>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length != 3 || !Guid.TryParseExact(fields[0], "D", out Guid guid) ||
                    (fields[1] != "0" && fields[1] != "1") || guid == Guid.Empty ||
                    fields[2].Contains('\r') || fields[2].Contains('\n') || !seen.Add(guid))
                    return null;
                result.Add((guid, fields[1] == "1", fields[2]));
            }
            if (result.Count == 0 || result.Count(static x => x.Item2) != 1) return null;
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadServiceRegistryString(RegistryKey key, string valueName, out string value)
    {
        value = string.Empty;
        if (!IsAvailable || key is null) return false;
        try
        {
            var buffer = new char[32768];
            if (spanky_try_read_service_registry_string(key.Handle, valueName, buffer, (uint)buffer.Length) == 0) return false;
            int end = Array.IndexOf(buffer, '\0');
            if (end < 0) return false;
            value = new string(buffer, 0, end);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadDriverRegistryType(RegistryKey key, out int type) =>
        TryReadDriverRegistryDword(key, "Type", out type);

    internal static bool TryReadDriverRegistryDword(RegistryKey key, string valueName, out int value)
    {
        value = 0;
        if (!IsAvailable || key is null) return false;
        try { return spanky_try_read_driver_registry_dword(key.Handle, valueName, out value) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static (string Product, string Build, string Display, string Ubr, string Cpu)? TryGetSystemIdentity()
    {
        if (!IsAvailable) return null;
        try
        {
            int sizeResult = spanky_get_system_identity_utf8(0, 0);
            if (sizeResult >= 0 || sizeResult == int.MinValue || sizeResult < -64 * 1024) return null;
            int required = -sizeResult;
            nint buffer = Marshal.AllocHGlobal(required);
            try
            {
                int written = spanky_get_system_identity_utf8(buffer, (uint)required);
                if (written < 0 || written >= required) return null;
                byte[] bytes = new byte[written];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                string? text = new UTF8Encoding(false, true).GetString(bytes);
                string[] fields = text.Split('\t');
                if (fields.Length != 5 || fields.Any(string.IsNullOrWhiteSpace) ||
                    fields.Any(field => field.AsSpan().IndexOfAny(SystemIdentitySeparators) >= 0)) return null;
                return (fields[0], fields[1], fields[2], fields[3], fields[4]);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadCurrentProcessCpuTime(out TimeSpan cpu)
    {
        cpu = default;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_current_process_cpu_ticks(out long ticks) == 0) return false;
            cpu = TimeSpan.FromTicks(ticks);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadCurrentProcessHandleCount(out int count)
    {
        count = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_handle_count(out count) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadCurrentProcessWorkingSet(out long bytes)
    {
        bytes = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_working_set(out bytes) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPhysicalMemory(out ulong total, out ulong available)
    {
        total = 0;
        available = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_physical_memory(out total, out available) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryStatus(
        out ulong total, out ulong available, out uint loadPercent)
    {
        total = available = 0;
        loadPercent = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_memory_status(out total, out available, out loadPercent) != 0 &&
                total > 0 && available <= total && loadPercent <= 100;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadNtfsTrimState(out bool enabled)
    {
        enabled = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_ntfs_trim_state(out int value) == 0 || (value != 0 && value != 1))
                return false;
            enabled = value == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// <summary>
    /// Reads the last-access update mode exactly as <c>fsutil behavior query
    /// disablelastaccess</c> prints it: the native side already drops bit 31, so a
    /// machine-managed store returns 0-3 instead of 2147483649. No verdict means the
    /// caller has to keep reading the tool.
    /// </summary>
    internal static bool TryReadLastAccessMode(out int mode)
    {
        mode = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_last_access_mode(out int value) == 0 || value < 0 || value > 3)
                return false;
            mode = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryState(out int largeSystemCache, out int prioritySeparation,
        out bool? automaticPagefile, out ulong total, out ulong available)
    {
        largeSystemCache = prioritySeparation = 0;
        automaticPagefile = null;
        total = available = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_memory_state(out largeSystemCache, out prioritySeparation,
                out int automatic, out int hasAutomatic, out total, out available) == 0 ||
                total == 0 || available > total || (hasAutomatic != 0 && automatic is not (0 or 1)))
                return false;
            if (hasAutomatic != 0) automaticPagefile = automatic != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPagefileUsage(out string summary)
    {
        summary = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            var buffer = new char[4096];
            if (spanky_try_read_pagefile_usage(buffer, (uint)buffer.Length, out uint length) == 0 ||
                length >= buffer.Length)
                return false;
            summary = new string(buffer, 0, (int)length);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAutomaticManagedPagefile(out bool value)
    {
        value = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_automatic_managed_pagefile(out int raw) == 0 || raw is not (0 or 1))
                return false;
            value = raw != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemPowerStatus(out byte batteryFlag)
    {
        batteryFlag = 255;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_power_status(out batteryFlag) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        idle = kernel = user = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_times(out idle, out kernel, out user) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadForegroundWindowIdentity(out nint window, out uint processId)
    {
        window = 0;
        processId = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_foreground_window_identity(out window, out processId) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLastInputTick(out uint tick)
    {
        tick = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_last_input_tick(out tick) != 0 && tick != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryQueryServiceStartType(string name, out uint startType, out int error)
    {
        startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_start_type(name, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryQueryServiceConfig(string name, out uint serviceType, out uint startType, out int error)
    {
        serviceType = 0; startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_config(name, out serviceType, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySetIntelBluetoothDeviceState(string instanceId, bool enable, out int error)
    {
        error = 0;
        if (!IsAllowedIntelBluetoothInstanceId(instanceId) || !IsAvailable) return false;
        try
        {
            int result = spanky_set_intel_bluetooth_device_state(instanceId, enable ? 1u : 0u);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static bool IsAllowedIntelBluetoothInstanceId(string? instanceId)
    {
        const string prefix = @"USB\VID_8087&PID_";
        if (instanceId is not { Length: > 27 and < 256 } ||
            !instanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            instanceId.Any(char.IsControl) || instanceId.Contains('"')) return false;
        int pidStart = prefix.Length;
        if (instanceId.Length <= pidStart + 5 || instanceId[pidStart + 4] != '\\') return false;
        for (int i = pidStart; i < pidStart + 4; i++)
            if (!Uri.IsHexDigit(instanceId[i])) return false;
        return true;
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatuses(
        IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < ServiceStatusBatchAbi || names == null) return null;
        string[] requested = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (requested.Length == 0)
            return new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
        if (requested.Length > 256) return null;

        int units = 0;
        foreach (string name in requested)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
                name.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
                return null;
            units += name.Length + 1;
        }
        if (units > 1024 * 1024) return null;

        var packed = new char[units];
        int offset = 0;
        foreach (string name in requested)
        {
            name.CopyTo(0, packed, offset, name.Length);
            offset += name.Length + 1;
        }

        GCHandle listHandle = GCHandle.Alloc(packed, GCHandleType.Pinned);
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_query_service_statuses_utf8(
                        listHandle.AddrOfPinnedObject(), units, requested.Length, buffer, capacity),
                    ref _serviceStatusQueryHint, 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var remaining = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, ServiceControllerStatus>(
                requested.Length, StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                int separator = line.LastIndexOf('\t');
                if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) ||
                    state > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                    return null;
                string name = line[..separator];
                if (!remaining.Remove(name)) return null;
                if (state != 0)
                    result.Add(name, (ServiceControllerStatus)state);
            }
            return remaining.Count == 0 ? result : null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
        finally { listHandle.Free(); }
    }

    internal readonly record struct ShellHandlerRow(string Clsid, string? Path);

    internal static IReadOnlyList<ShellHandlerRow>? TryGetShellHandlerRows()
    {
        if (!IsAvailable || Version < ShellHandlerRowsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_shell_handler_rows_utf8,
                    ref _shellHandlerRowsHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            string[] lines = text.Split('\n');
            var rows = new List<ShellHandlerRow>(lines.Length);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 2) return null;
                string? clsid = DecodeCell(cells[0]);
                string? path = DecodeCell(cells[1]);
                if (string.IsNullOrWhiteSpace(clsid)) return null;
                rows.Add(new ShellHandlerRow(clsid, path));
                if (rows.Count > 4096) return null;
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal readonly record struct ContextMenuHandlerRow(
        string Name, string Clsid, int Location, bool Enabled);

    internal static IReadOnlyList<ContextMenuHandlerRow>? TryGetContextMenuHandlers()
    {
        if (!IsAvailable || Version < ContextMenuHandlersAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_context_menu_handlers_utf8,
                    ref _contextMenuHandlersHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<ContextMenuHandlerRow>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var rows = new List<ContextMenuHandlerRow>(lines.Length);
            foreach (string line in lines)
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 4 ||
                    !int.TryParse(cells[2], System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out int location) ||
                    location is < 0 or > 2 || cells[3] is not ("0" or "1"))
                    return null;
                string? name = DecodeCell(cells[0]);
                string? clsid = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(name) || name.Length > 16_384 ||
                    name.Contains('\\') || name.Contains('\0') ||
                    string.IsNullOrEmpty(clsid) || !clsid.StartsWith('{'))
                    return null;
                rows.Add(new ContextMenuHandlerRow(name, clsid, location, cells[3] == "0"));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyDictionary<string, string>? TryReadPowerShellModuleVersions(
        IReadOnlyList<string> names, IReadOnlyList<string> roots, CancellationToken token)
    {
        if (!IsAvailable || Version < PowerShellModulesAbi || names == null || roots == null ||
            names.Count == 0 || names.Count > 64 || roots.Count == 0 || roots.Count > 64)
            return null;

        token.ThrowIfCancellationRequested();
        string[] requested = names.ToArray();
        string[] rootList = roots.ToArray();

        static char[]? Pack(IReadOnlyList<string> values, int maxItemUnits)
        {
            int units = 0;
            foreach (string value in values)
            {
                if (string.IsNullOrEmpty(value) || value.Length > maxItemUnits)
                    return null;
                units += value.Length + 1;
            }
            if (units > 2 * 1024 * 1024) return null;

            var packed = new char[units];
            int offset = 0;
            foreach (string value in values)
            {
                value.CopyTo(0, packed, offset, value.Length);
                offset += value.Length + 1;
            }
            return packed;
        }

        try
        {
            char[]? packedNames = Pack(requested, 256);
            char[]? packedRoots = Pack(rootList, 32_767);
            if (packedNames == null || packedRoots == null) return null;
            var cancelBox = new int[1];
            CancellationTokenRegistration registration = default;
            GCHandle namesHandle = default;
            GCHandle rootsHandle = default;
            GCHandle cancelHandle = default;
            try
            {
                if (token.CanBeCanceled)
                    registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                namesHandle = GCHandle.Alloc(packedNames, GCHandleType.Pinned);
                rootsHandle = GCHandle.Alloc(packedRoots, GCHandleType.Pinned);
                cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);

                if (!TryReadUtf8Snapshot(
                        (buffer, capacity) => spanky_resolve_powershell_modules_utf8(
                            namesHandle.AddrOfPinnedObject(), packedNames.Length, requested.Length,
                            rootsHandle.AddrOfPinnedObject(), packedRoots.Length, rootList.Length,
                            cancelHandle.AddrOfPinnedObject(), buffer, capacity),
                        ref _powerShellModuleVersionsHint, 1024 * 1024, out byte[] bytes))
                    return null;

                token.ThrowIfCancellationRequested();
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0 || !text.EndsWith('\n')) return null;
                string[] lines = text[..^1].Split('\n');
                if (lines.Length != requested.Length) return null;

                var remaining = new HashSet<string>(requested, StringComparer.Ordinal);
                if (remaining.Count != requested.Length) return null;
                var result = new Dictionary<string, string>(requested.Length, StringComparer.Ordinal);
                foreach (string line in lines)
                {
                    string[] cells = line.Split('\t');
                    if (cells.Length != 2) return null;
                    string? name = DecodeCell(cells[0]);
                    if (string.IsNullOrEmpty(name) || !remaining.Remove(name)) return null;
                    string version = cells[1] == "-" ? "Missing" : cells[1];
                    if (version != "Missing" &&
                        (!System.Version.TryParse(version, out System.Version? parsed) ||
                         parsed.ToString() != version))
                        return null;
                    if (!result.TryAdd(name, version)) return null;
                }
                return result.Count == requested.Length ? result : null;
            }
            finally
            {
                if (cancelHandle.IsAllocated) cancelHandle.Free();
                if (rootsHandle.IsAllocated) rootsHandle.Free();
                if (namesHandle.IsAllocated) namesHandle.Free();
                registration.Dispose();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_service_status_snapshot_utf8,
                    ref _serviceStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(bytes.Length / 24, StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('	');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                        return null;
                    if (!result.TryAdd(line[..separator], (ServiceControllerStatus)state)) return null;
                }
                return result.Count == 0 ? null : result;
            }
        }
        // Only a missing or unreadable binary retires the native core; a bad
        // payload from one call is a no-verdict for that call alone.
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal static IReadOnlyList<ServiceControllerStatus>? TryGetServiceDependentsStatus(string serviceName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(serviceName) ||
            serviceName.Length > 256 || serviceName.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
            return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_service_dependents_status_utf8(serviceName,buffer, capacity),
                    ref _serviceDependentsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0) return Array.Empty<ServiceControllerStatus>();
                if (!text.EndsWith('\n')) return null;

                var result = new List<ServiceControllerStatus>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] lines = text.Split('\n');
                for (int index = 0; index < lines.Length; index++)
                {
                    string line = lines[index];
                    if (line.Length == 0 && index == lines.Length - 1) continue; // final newline
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || separator == line.Length - 1 ||
                        string.IsNullOrWhiteSpace(line[..separator]) ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 ||
                        !seen.Add(line[..separator]) ||
                        !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7)
                        return null;
                    result.Add((ServiceControllerStatus)state);
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetDriverStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_driver_status_snapshot_utf8,
                    ref _driverStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7 ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 || !result.TryAdd(line[..separator], (ServiceControllerStatus)state))
                        return null;
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal readonly record struct InventoryHealthCounts(
        int ServicesObserved,
        int ServicesStopped,
        int DriversObserved,
        int DriversStopped,
        int PnpDevicesObserved,
        int PnpDevicesPresent,
        int PnpDevicesDisabled,
        int PnpDevicesNotPresent,
        int PnpDevicesOtherProblems);

    internal static InventoryHealthCounts? TryGetInventoryHealthCounts()
    {
        if (!IsAvailable || Version < InventoryHealthCountsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_inventory_health_counts_utf8,
                    ref _inventoryHealthCountsHint, 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            string[] fields = text[..^1].Split('\t');
            if (fields.Length != 9 ||
                !int.TryParse(fields[0], out int servicesObserved) ||
                !int.TryParse(fields[1], out int servicesStopped) ||
                !int.TryParse(fields[2], out int driversObserved) ||
                !int.TryParse(fields[3], out int driversStopped) ||
                !int.TryParse(fields[4], out int pnpObserved) ||
                !int.TryParse(fields[5], out int pnpPresent) ||
                !int.TryParse(fields[6], out int pnpDisabled) ||
                !int.TryParse(fields[7], out int pnpAbsent) ||
                !int.TryParse(fields[8], out int pnpProblems))
                return null;
            if (servicesObserved < 0 || servicesStopped < 0 || servicesStopped > servicesObserved ||
                driversObserved < 0 || driversStopped < 0 || driversStopped > driversObserved ||
                pnpObserved < 0 || pnpPresent < 0 || pnpDisabled < 0 || pnpAbsent < 0 ||
                pnpProblems < 0 || pnpDisabled > pnpObserved || pnpProblems > pnpPresent ||
                (long)pnpPresent + pnpAbsent != pnpObserved)
                return null;
            return new InventoryHealthCounts(servicesObserved, servicesStopped,
                driversObserved, driversStopped, pnpObserved, pnpPresent,
                pnpDisabled, pnpAbsent, pnpProblems);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_snapshot_utf8,
                    ref _fixedVolumeSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 3 || fields[0].Length != 3 || fields[0][0] is < 'A' or > 'Z' || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        !ulong.TryParse(fields[1], out ulong available) || !ulong.TryParse(fields[2], out ulong total) ||
                        total == 0 || available > total)
                        continue;
                    result.Add((fields[0], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<string>? TryGetFixedDriveRoots()
    {
        var snapshot = TryGetFixedVolumeSnapshot();
        return snapshot?.Select(static x => x.Name).ToArray();
    }

    internal static IReadOnlyList<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeMetadata()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_metadata_utf8,
                    ref _fixedVolumeMetadataHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 5 || fields[0].Length != 3 || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        string.IsNullOrWhiteSpace(fields[1]) || !ulong.TryParse(fields[3], out ulong available) ||
                        !ulong.TryParse(fields[4], out ulong total) || total == 0 || available > total)
                        continue;
                    result.Add((fields[0], fields[1], fields[2], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(uint Index, string Model, string Bus, string Status, ulong SizeBytes, string Firmware, string Pnp, uint Partition, double? Temperature)>? TryGetPhysicalDiskSnapshot()
    {
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_physical_disk_snapshot_utf8(buffer, capacity),
                    ref _physicalDiskSnapshotHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (!text.EndsWith('\n')) return null;
                var result = new List<(uint, string, string, string, ulong, string, string, uint, double?)>();
                foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 9 ||
                        !uint.TryParse(fields[0], out uint index) ||
                        !ulong.TryParse(fields[4], out ulong sizeBytes) || sizeBytes == 0 ||
                        !uint.TryParse(fields[7], out uint partition) ||
                        string.IsNullOrWhiteSpace(fields[1]) || string.IsNullOrWhiteSpace(fields[2]) ||
                        string.IsNullOrWhiteSpace(fields[3]) || string.IsNullOrWhiteSpace(fields[6]) ||
                        fields.Any(static field => field.Contains('\t') || field.Contains('\r') || field.Contains('\n')) ||
                        (!string.IsNullOrEmpty(fields[8]) &&
                         (!double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double parsedTemperature) || parsedTemperature <= 0 || parsedTemperature >= 200)))
                        continue;
                    double? temperature = double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : null;
                    result.Add((index, fields[1], fields[2], fields[3], sizeBytes, fields[5], fields[6], partition, temperature));
                }
                return result.Count == 0 ? null : result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (SEHException) { return null; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException or DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyList<(string Kind, string[] Fields)>? TryGetSmbiosMemoryInventory()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => (nint) spanky_try_read_smbios_memory_inventory_utf8(buffer, (uint) capacity),
                    ref _smbiosMemoryInventoryHint, 1024 * 1024, out byte[] bytes))
                return null;
            {
                var rows = new List<(string Kind, string[] Fields)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if ((fields[0] == "B" && fields.Length == 3) || (fields[0] == "R" && fields.Length == 7) ||
                        (fields[0] == "T" && fields.Length == 2))
                        rows.Add((fields[0], fields[1..]));
                }
                return rows.Count == 0 ? null : rows;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryGetInterfaceMtu(uint interfaceIndex, ushort family, out uint mtu)
    {
        mtu = 0;
        if (!IsAvailable || interfaceIndex == 0 || family is not (2 or 23)) return false;
        try { return spanky_try_get_interface_mtus(interfaceIndex, family, out mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIpv4DfEcho(uint destinationAddress, ushort payloadBytes, uint timeoutMs, out bool success)
    {
        success = false;
        if (!IsAvailable || destinationAddress == 0 || payloadBytes is < 548 or > 1472 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            success = spanky_try_ipv4_df_echo(destinationAddress, payloadBytes, timeoutMs) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIcmpEcho(string target, uint timeoutMs, out bool success, out uint roundTripMs)
    {
        success = false;
        roundTripMs = 0;
        if (!IsAvailable || Version < NetworkEchoAbi || string.IsNullOrWhiteSpace(target) ||
            target.Length > 1023 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            int verdict = spanky_try_icmp_echo(target, timeoutMs, out uint rtt);
            if (verdict is not (1 or 2)) return false;
            success = verdict == 2;
            roundTripMs = rtt;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (SEHException) { return false; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return false; }
    }

    internal static int TryDnsUdpQuery(string address, int port, byte[] request, int timeoutMs,
        byte[] responseBuffer, out int responseLength, out double elapsedMs)
    {
        responseLength = 0;
        elapsedMs = 0;
        if (!IsAvailable || Version < DnsUdpAbi || string.IsNullOrWhiteSpace(address) ||
            address.Length > 63 || port is < 1 or > 65535 || request == null ||
            request.Length is < 12 or > 512 || timeoutMs is < 1 or > 5000 ||
            responseBuffer == null || responseBuffer.Length < 65507)
            return 0;
        try
        {
            int verdict = spanky_try_dns_udp_query(address, (ushort)port, request,
                (nuint)request.Length, (uint)timeoutMs, responseBuffer,
                (nuint)responseBuffer.Length, out nuint length, out ulong elapsedUs);
            if (verdict is not (1 or 2)) return 0;
            if (verdict == 1)
            {
                if (length > (nuint)responseBuffer.Length) return 0;
                responseLength = (int)length;
            }
            elapsedMs = elapsedUs / 1000.0;
            return verdict;
        }
        catch (EntryPointNotFoundException) { return 0; }
        catch (DllNotFoundException) { _available = false; return 0; }
        catch (BadImageFormatException) { _available = false; return 0; }
        catch (SEHException) { return 0; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return 0; }
    }

    internal static bool TrySetInterfaceMtu(uint interfaceIndex, ushort family, uint mtu)
    {
        if (!IsAvailable || interfaceIndex == 0 || (family != 2 && family != 23) ||
            mtu < 576 || mtu > 9000 || (family == 23 && mtu < 1280)) return false;
        try { return spanky_try_set_interface_mtu(interfaceIndex, family, mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static IReadOnlyList<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>? TryGetNetworkAdapterSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_network_adapter_snapshot_utf8(buffer, capacity),
                    ref _networkAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 8 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') || fields[1].Contains('\r') || fields[1].Contains('\n') ||
                        !uint.TryParse(fields[2], out uint type) || !uint.TryParse(fields[3], out uint status) ||
                        !ulong.TryParse(fields[4], out ulong speed) || !uint.TryParse(fields[5], out uint mtu) ||
                        !uint.TryParse(fields[6], out uint ipv4Index) || !uint.TryParse(fields[7], out uint ipv6Index))
                        return null;
                    result.Add((fields[0], fields[1], type, status, speed, mtu, ipv4Index, ipv6Index));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static (bool? FullDuplex, bool? RssEnabled, int? ReceiveQueues, bool? RscIpv4)? TryGetNetAdapterCim(string description, string name)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(description) || string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_net_adapter_cim_utf8(description, name,buffer, capacity),
                    ref _netAdapterCimHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string[] lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 1) return null;
                string[] fields = lines[0].TrimEnd('\r').Split('\t');
                if (fields.Length != 4 ||
                    !int.TryParse(fields[0], out int fullDuplex) || !int.TryParse(fields[1], out int rss) ||
                    !int.TryParse(fields[2], out int queues) || !int.TryParse(fields[3], out int rsc) ||
                    fullDuplex is not (-1 or 0 or 1) || rss is not (-1 or 0 or 1) ||
                    rsc is not (-1 or 0 or 1) || queues < -1)
                    return null;
                return (TriState(fullDuplex), TriState(rss), queues == -1 ? null : queues, TriState(rsc));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Description, long CreationUnixMs)>? TryGetSystemRestoreRecords()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_system_restore_records_utf8(buffer, capacity),
                    ref _systemRestoreRecordsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseRestoreRecords(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Description, long CreationUnixMs)>? ParseRestoreRecords(string text)
    {
        var result = new List<(string, long)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !long.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out long created) ||
                created < -1)
                return null;
            result.Add((fields[0], created));
        }
        return result;
    }

    internal static IReadOnlyList<(string Name, int InstallState)>? TryGetOptionalFeatureStates()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_optional_feature_states_utf8(buffer, capacity),
                    ref _optionalFeatureStatesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseOptionalFeatureStates(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Name, int InstallState)>? ParseOptionalFeatureStates(string text)
    {
        var result = new List<(string, int)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !int.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int state) ||
                state < -1)
                return null;
            result.Add((fields[0], state));
        }
        return result;
    }

    private static bool? TriState(int value) => value switch { 1 => true, 0 => false, _ => null };

    /// Memory Compression switch as the PS_MMAgent provider reports it.
    /// `null` means the state is unresolved, which is not the same as disabled.
    internal static bool? TryGetMemoryCompressionState()
    {
        if (!IsAvailable) return null;
        try
        {
            return TriState(spanky_get_memory_compression_state());
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Whether a CIM namespace answers a connect attempt. `null` means the
    /// probe itself could not run, so the caller must not treat it as missing.
    internal static bool? TryIsCimNamespaceAvailable(string namespacePath)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(namespacePath)) return null;
        try
        {
            return TriState(spanky_is_cim_namespace_available(namespacePath));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Disabled `ms_tcpip6` / `ms_pacer` bindings offered by the binding repair.
    /// `null` means the read failed; an empty list means nothing needs repair.
    internal static IReadOnlyList<(string Name, string ComponentId)>? TryGetDisabledBindings()
    {
        if (!IsAvailable) return null;
        try
        {
            string? text = ReadCimRows((buffer, capacity) => spanky_get_disabled_bindings_utf8(buffer, capacity));
            return text is null ? null : ParseDisabledBindings(text);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Link settings for one adapter. `-3` is a provider-rejected query, `-2` a
    /// class without a row, `-1` an unreadable property; `null` means the whole
    /// read did not run, which is not the same as the adapter being absent.
    internal static (int MediaConnectState, int Rss, int RscIpv4, int RscIpv6, int SelectiveSuspend)?
        TryGetNicLinkSettings(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            string? text = ReadCimRows(
                (buffer, capacity) => spanky_get_nic_link_settings_utf8(adapterName, buffer, capacity));
            if (text is null || text.Length == 0) return null;
            string[] fields = text.TrimEnd('\n').TrimEnd('\r').Split('\t');
            if (fields.Length != 5) return null;
            int[] value = new int[5];
            for (int i = 0; i < 5; i++)
                if (!int.TryParse(fields[i], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out value[i]) || value[i] < -3)
                    return null;
            return (value[0], value[1], value[2], value[3], value[4]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// `MediaConnectState` for one adapter, re-read on every call because the
    /// link wait must observe the transition to Up. `null` means the read did
    /// not run, which is not the same as the link being down.
    internal static int? TryGetNicMediaConnectState(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            int state = spanky_get_nic_media_connect_state(adapterName);
            return state == -4 ? null : state;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // Advanced property rows carry instance paths and option lists, so they are
    // the largest CIM answer; a buffer that already fits keeps the read at one
    // query. Only a genuinely oversized answer pays for the second round.
    private const int CimRowsCapacity = 16 * 1024;

    /// Advanced driver properties for one adapter as native TSV rows. `null`
    /// means the read cannot be trusted; an empty string is the honest answer
    /// that the adapter publishes no advanced properties at all.
    internal static string? TryGetNicAdvancedProperties(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_get_nic_advanced_properties_utf8(adapterName, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // HID discovery is an enumeration of device interfaces, not a query, but it
    // shares the two-step ABI: empty answer means no matching interface and null
    // means the enumeration itself could not be trusted.
    internal static string? TryFindHidControllerPath(ushort vendorId, ushort productId)
    {
        if (!IsAvailable) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_find_hid_controller_path_utf8(vendorId, productId, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // One SL-Infinity tachometer transaction on the handle the caller keeps
    // open. 1 fills four RPMs, 2..=7 name which refusal the caller must report
    // in its own words, and -1 means this build has no native HID read so the
    // caller still has its own transaction. The native side writes four 32-bit
    // words, which is exactly the int[] layout.
    internal static int TryLianLiReadFanRpms(nint handle, int[] rpms, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || rpms.Length < 4) return -1;
        try
        {
            return spanky_lianli_read_fan_rpms(handle, rpms, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    // NVML is optional: the native side owns the probe cooldown, the cached
    // device handle and the stale-handle recovery, so a 0 answer is final and
    // must not start a second, independent initialization.
    internal static int TryReadNvmlUtilization(out uint gpuPercent)
    {
        gpuPercent = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_utilization(out gpuPercent);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryReadNvmlTemperature(out uint celsius)
    {
        celsius = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_temperature(out celsius);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static void TryShutdownNvml()
    {
        if (!IsAvailable) return;
        try
        {
            spanky_shutdown_nvml();
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    // WMI can still hold its own reference to the sink after the subscription
    // is stopped, so the trampoline is rooted for the whole process lifetime and
    // only the handler is swapped. A collected delegate would leave WMI calling
    // a freed thunk from one of its worker threads.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventIndication(ulong serial);

    private static readonly EventIndication WmiIndication = serial =>
    {
        // Nothing may unwind into the native COM vtable. The handler already
        // logs its own failures; this is only the last net.
        try { Volatile.Read(ref _wmiIndicationHandler)?.Invoke(serial); }
        catch { }
    };

    private static Action<ulong>? _wmiIndicationHandler;

    /// Subscribes to a CIM event query. `0` means WMI accepted the
    /// registration and the callback is live, any other value means nothing is
    /// running and the caller must watch on its own.
    internal static int TryStartWmiEvents(string scope, string query, Action<ulong> onIndication)
    {
        if (!IsAvailable) return -1;
        Volatile.Write(ref _wmiIndicationHandler, onIndication);
        try
        {
            int started = spanky_wmi_events_start(
                scope, query, Marshal.GetFunctionPointerForDelegate(WmiIndication));
            if (started != 0) Volatile.Write(ref _wmiIndicationHandler, null);
            return started;
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (DllNotFoundException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (BadImageFormatException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
    }

    internal static void TryStopWmiEvents()
    {
        Volatile.Write(ref _wmiIndicationHandler, null);
        if (!IsAvailable) return;
        try
        {
            spanky_wmi_events_stop();
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static int TryGetWmiEventStatus()
    {
        if (!IsAvailable) return int.MinValue;
        try
        {
            return spanky_wmi_events_last_status();
        }
        catch (EntryPointNotFoundException) { return int.MinValue; }
        catch (DllNotFoundException) { _available = false; return int.MinValue; }
        catch (BadImageFormatException) { _available = false; return int.MinValue; }
    }

    // Authenticode answers stay authoritative or not: 0 carries the signer
    // display name, -3 and -4 are the OS verdict, and -1/-2/-5 mean the native
    // layer produced nothing so the caller must verify on its own.
    private const nuint AuthenticodeSignerCapacity = 4096;

}
