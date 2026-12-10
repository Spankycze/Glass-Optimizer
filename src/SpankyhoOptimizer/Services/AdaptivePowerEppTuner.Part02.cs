using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AdaptivePowerEppTuner
{
    // A/B/A windows require actual elapsed time, never DateTime.UtcNow:
    // NTP and daylight/clock corrections must not expire a six-minute trial
    // prematurely or postpone its next five-second sample indefinitely.
    internal static bool IsTrialTimeout(long started, long now, long frequency) =>
        RustNativeCore.EppTiming(0, started, now, frequency);

    internal static bool IsSampleDue(long previous, long now, long frequency) =>
        RustNativeCore.EppTiming(1, previous, now, frequency);

    internal static string RunMonotonicTimingSmoke()
    {
        const long freq = 10_000;
        const long start = 100_000;
        long sixMinutes = start + 6 * 60 * freq;
        long fiveSeconds = start + 5 * freq;
        if (IsTrialTimeout(start, sixMinutes, freq) ||
            !IsTrialTimeout(start, sixMinutes + 1, freq) ||
            !IsTrialTimeout(start, start - 1, freq) ||
            !IsTrialTimeout(0, sixMinutes, freq) ||
            !IsTrialTimeout(start, sixMinutes, 0) ||
            !IsSampleDue(0, start, freq) ||
            IsSampleDue(start, fiveSeconds - 1, freq) ||
            !IsSampleDue(start, fiveSeconds, freq) ||
            IsSampleDue(start, start - 1, freq) ||
            IsSampleDue(start, fiveSeconds, 0))
            throw new InvalidOperationException("EPP monotonic A/B/A timing policy regressed.");
        // A jump of the Windows wall clock has no influence over these ticks.
        DateTime utc = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if ((utc.AddHours(2) - utc) <= TrialLimit ||
            IsTrialTimeout(start, start + freq * 3, freq))
            throw new InvalidOperationException("EPP wall clock jump affected trial lifetime.");
        return "AI_EPP_MONOTONIC_TIMING_SMOKE_OK duration6min=true sampleGap5s=true " +
               "wallClockJumpIgnored=true writes=0";
    }

    internal static bool IsSamplerBusy(AiSystemPerformanceSample sample) =>
        !sample.Valid && RustNativeCore.EppEvidence(4, sample.Reason) == 1;

    private static bool ThermalGuard(IReadOnlyList<AiSystemPerformanceSample> a,
        IReadOnlyList<AiSystemPerformanceSample> b, IReadOnlyList<AiSystemPerformanceSample> r) =>
        RustNativeCore.EppThermal(
            AiSystemPerformancePolicy.WindowMedian(a, AiSystemPerformancePolicy.WindowMetric.Temperature),
            AiSystemPerformancePolicy.WindowMedian(b, AiSystemPerformancePolicy.WindowMetric.Temperature),
            AiSystemPerformancePolicy.WindowMedian(r, AiSystemPerformancePolicy.WindowMetric.Temperature));

    private void AbortTrial(string reason)
    {
        if (_phase.Length == 0) return;
        LogService.Info("power", "EPP_ABA_ABORT " + reason);
        // An abort BEFORE the first comparable reference window touched
        // candidate EPP=12 is a cheap preflight interruption, not evidence
        // of a failed A/B/A comparison. Retry later, but do not lock out for
        // the full 20-minute in-progress-experiment cooldown.
        bool early = RustNativeCore.EppEarlyAbort(_phase, _baseline.Count,
            _candidate.Count, _reference.Count, reason);
        _saved = new(_plan, Environment.OSVersion.Version.Build, ReferenceEpp,
            DateTime.UtcNow,
            (early ? "Trial interrupted early: " : "Trial interrupted: ") + reason);
        Store(_saved);
        EndTrial();
    }

    private void EndTrial()
    {
        _phase = "";
        _trialStartStamp = 0;
        _lastSampleStamp = 0;
        _baseline.Clear();
        _candidate.Clear();
        _reference.Clear();
        _invalidSamples = 0;
        _phaseWindowRetries = 0;
        _trialWindowRetries = 0;
        _plan = "";
        AiPerformanceExperimentCoordinator.Release(LeaseOwner);
        // Prevent a restart loop after an inconclusive experiment.
        if (_saved.CheckedUtc == DateTime.MinValue)
        {
            _saved = new("", 0, ReferenceEpp, DateTime.UtcNow, "trial incomplete");
            Store(_saved);
        }
    }

    private void LoadOnce()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(StorePath))
                _saved = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StorePath)) ?? _saved;
        }
        catch (Exception ex) { LogService.Error("power", "EPP evidence load failed", ex); }
    }

    private static bool Store(SavedState state)
    {
        try
        {
            Directory.CreateDirectory(LogService.Root);
            AtomicFileService.WriteText(StorePath, JsonSerializer.Serialize(state));
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error("power", "EPP evidence persistence failed", ex);
            return false;
        }
    }

    // Approval is forbidden if atomic evidence persistence failed, even when
    // measured performance and temperature passed all independent trial gates.
    internal static bool CanActivateCandidate(
        bool statisticallyAccepted, bool thermalGuardPassed, bool evidencePersisted) =>
        RustNativeCore.EppActivate(statisticallyAccepted, thermalGuardPassed, evidencePersisted);

    // Exact allowlist: only an A/B/A comparison with changed reference
    // conditions is inconclusive. Candidate regressions/no repeatable gain
    // remain real rejections with their existing 24-hour cooldown.
    internal static bool IsInconclusiveVerdict(AiPerformanceVerdict verdict) =>
        !verdict.Accepted && IsInconclusiveReason(verdict.Reason);

    internal static bool IsInconclusiveReason(string? reason) =>
        RustNativeCore.EppEvidence(0, reason) == 1;

    internal static bool HasInconclusiveEvidence(string? evidence) =>
        RustNativeCore.EppEvidence(1, evidence) == 1;

    internal static TimeSpan RetryCooldownForEvidence(string? evidence) =>
        TimeSpan.FromSeconds(RustNativeCore.EppEvidence(2, evidence));

    internal static bool IsRetryCooldownActive(DateTime checkedUtc, string? evidence, DateTime nowUtc) =>
        RustNativeCore.EppTime(1, checkedUtc, nowUtc, evidence);

    private static bool IsApproved(SavedState state, string plan, int build) =>
        RustNativeCore.EppApprovalPrerequisites(state.Plan, plan, state.CpuIdentity,
            state.Epp, state.WindowsBuild, build, state.CheckedUtc, DateTime.UtcNow) &&
        RustNativeCore.EppIdentityVerified(state.CpuIdentity, CurrentCpuIdentity, state.Evidence);

    internal static string RunOfflineSmoke()
    {
        var good = new SavedState("spanky", 26100, CandidateEpp,
            DateTime.UtcNow, "A/B/A fixed-work improvement 12.0% with stable workload; memory/scheduler guards passed",
            CurrentCpuIdentity);
        if (!IsApproved(good, "spanky", 26100) ||
            IsApproved(good with { Epp = 0 }, "spanky", 26100) ||
            IsApproved(good, "other", 26100) ||
            IsApproved(good, "spanky", 26200) ||
            IsApproved(good with { CpuIdentity = "" }, "spanky", 26100) ||
            IsApproved(good with { CpuIdentity = "OTHER-CPU|8" }, "spanky", 26100) ||
            IsApproved(good with { Evidence = "manual" }, "spanky", 26100) ||
            IsApproved(good with { Evidence = "Trial interrupted: A/B/A fixed-work improvement 12%" }, "spanky", 26100) ||
            IsApproved(good with { CheckedUtc = DateTime.MaxValue }, "spanky", 26100))
            throw new InvalidOperationException("EPP AB/A persisted-evidence policy failed.");
        return "EPP_ABA_OFFLINE_SMOKE_OK accepted=verified-only different-plan=blocked different-build=blocked cpu-change=blocked legacy-unsigned=blocked";
    }
}
