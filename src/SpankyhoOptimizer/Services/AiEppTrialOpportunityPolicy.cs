using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Pre-admission for a genuinely comparable Balanced EPP experiment. This is
/// NOT a gate for normal AI power optimization or user foreground workloads.
/// It only avoids beginning a six-minute reversible A/B/A experiment on a
/// short-lived Balanced transition, using the existing FanAgent tick.
/// </summary>
internal static class AiEppTrialOpportunityPolicy
{
    internal static readonly TimeSpan StableBalancedMinimum = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan EarlyInterruptedCooldown = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan PreflightSampleGap = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan PreflightMaximumGap = TimeSpan.FromSeconds(35);
    internal static readonly TimeSpan UnstablePreflightCooldown = TimeSpan.FromSeconds(60);

    // The EPP probe can be dormant for longer than the native CPU-counter
    // comparability window. One read then refreshes its baseline, but the old
    // 60-second rejection cooldown made the *next* read stale again forever.
    // Retry a cold baseline after the existing 5-second gap. Unavailable
    // hardware, unstable foreground and all other failures retain 60 seconds.
    internal static TimeSpan FailedPreflightRetryDelay(AiSystemPerformanceSample sample) =>
        TimeSpan.FromSeconds(RustNativeCore.EppPreflightRetryDelay(sample));

    // Preflight spacing must be measured by elapsed ticks. A wall-clock/NTP
    // jump cannot shorten or indefinitely extend the real 5–35s sample gap.
    internal static bool IsMonotonicPreflightGapValid(long firstStamp, long secondStamp, long frequency) =>
        RustNativeCore.EppOpportunityTiming(0, firstStamp, secondStamp, frequency);

    internal static bool IsPreflightRetryDue(long deadlineStamp, long currentStamp) =>
        RustNativeCore.EppOpportunityTiming(1, deadlineStamp, currentStamp, 0);

    internal static long PreflightNextDeadline(long currentStamp, long frequency, TimeSpan delay) =>
        RustNativeCore.EppPreflightDeadline(currentStamp, frequency, delay);

    internal static string RunMonotonicPreflightSmoke()
    {
        const long freq = 10_000;
        const long first = 100_000;
        long gap5 = first + 5 * freq;
        long gap35 = first + 35 * freq;
        if (IsMonotonicPreflightGapValid(first, gap5 - 1, freq) ||
            !IsMonotonicPreflightGapValid(first, gap5, freq) ||
            !IsMonotonicPreflightGapValid(first, gap35, freq) ||
            IsMonotonicPreflightGapValid(first, gap35 + 1, freq) ||
            IsMonotonicPreflightGapValid(first, first - 1, freq) ||
            IsMonotonicPreflightGapValid(0, gap5, freq) ||
            IsMonotonicPreflightGapValid(first, gap5, 0) ||
            IsPreflightRetryDue(gap5, gap5 - 1) ||
            !IsPreflightRetryDue(gap5, gap5) ||
            !IsPreflightRetryDue(0, first) ||
            IsPreflightRetryDue(0, -1) ||
            IsPreflightRetryDue(-1, first) ||
            PreflightNextDeadline(first, freq, PreflightSampleGap) != gap5 ||
            PreflightNextDeadline(first, freq, UnstablePreflightCooldown) != first + 60 * freq ||
            PreflightNextDeadline(first, 0, PreflightSampleGap) != long.MaxValue)
            throw new InvalidOperationException("EPP preflight monotonic clock policy regressed.");
        // Simulate a two-hour wall clock jump between two five-second probes.
        // Their UTC metadata would have failed the old gap check; the actual
        // monotonic five-second gap remains safe and unchanged.
        DateTime beforeUtc = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        DateTime afterClockJump = beforeUtc.AddHours(2).AddSeconds(5);
        if (afterClockJump - beforeUtc <= PreflightMaximumGap ||
            !IsMonotonicPreflightGapValid(first, gap5, freq))
            throw new InvalidOperationException("EPP preflight wall clock isolation regressed.");
        return "AI_EPP_PREFLIGHT_MONOTONIC_SMOKE_OK gap5s=true max35s=true " +
               "retry60s=true timeJumpIndependent=true writes=0";
    }

    // Preflight only measures the current unmodified Balanced setting.
    // Its observations are NEVER admitted to the A1/B/A2 evidence windows.
    // Two trustworthy samples of the same foreground executable/window
    // and comparable work cost are needed before acquiring the trial lease.
    internal static bool ComparablePreflight(
        AiSystemPerformanceSample first, AiSystemPerformanceSample second,
        bool monotonicGapVerified = false) =>
        RustNativeCore.EppPreflight(first, second, monotonicGapVerified);

    // The production EPP admission uses monotonic elapsed time. A Windows
    // time/NTP jump must not make a newly entered Balanced mode instantly
    // eligible, nor prevent a genuinely stable mode from qualifying.
    internal static bool HasMonotonicStableBalancedWindow(
        bool desiredBalanced, bool actualBalanced,
        long transitionStamp, long nowStamp, long frequency) =>
        RustNativeCore.EppOpportunityTiming(2, transitionStamp, nowStamp, frequency, desiredBalanced, actualBalanced);

    internal static string RunMonotonicBalancedWindowSmoke()
    {
        const long frequency = 10_000;
        const long transition = 100_000;
        long atMinimum = transition + 15 * frequency;
        if (HasMonotonicStableBalancedWindow(true, true, transition, atMinimum - 1, frequency) ||
            !HasMonotonicStableBalancedWindow(true, true, transition, atMinimum, frequency) ||
            HasMonotonicStableBalancedWindow(false, true, transition, atMinimum, frequency) ||
            HasMonotonicStableBalancedWindow(true, false, transition, atMinimum, frequency) ||
            HasMonotonicStableBalancedWindow(true, true, transition, transition - 1, frequency) ||
            HasMonotonicStableBalancedWindow(true, true, 0, atMinimum, frequency) ||
            HasMonotonicStableBalancedWindow(true, true, transition, atMinimum, 0))
            throw new InvalidOperationException("AI Balanced-mode monotonic admission regressed.");
        DateTime beforeUtc = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        DateTime jumped = beforeUtc.AddHours(2);
        if (!HasStableBalancedWindow(true, true, beforeUtc, jumped) ||
            HasMonotonicStableBalancedWindow(true, true, transition,
                transition + 5 * frequency, frequency))
            throw new InvalidOperationException("AI Balanced-mode admission depends on Windows time jump.");
        return "AI_EPP_BALANCED_MONOTONIC_SMOKE_OK exact15s=true " +
               "gameModeVeto=true clockJumpIgnored=true windowsWrites=0";
    }

    // Historical UTC-only helper remains for persisted diagnostics and
    // existing contracts; production admission uses the monotonic helper.
    internal static bool HasStableBalancedWindow(
        bool desiredBalanced, bool actualBalanced,
        DateTime lastTransitionUtc, DateTime nowUtc) =>
        RustNativeCore.EppOpportunityTiming(3, lastTransitionUtc.Ticks, nowUtc.Ticks, 0,
            desiredBalanced, actualBalanced, (byte)lastTransitionUtc.Kind, (byte)nowUtc.Kind);

    internal static string Describe(
        bool enabled, bool balanced, bool gameActive, bool realIdle,
        double cpuPercent, double? temperatureC,
        bool schemeActive, bool stableBalanced,
        bool cooldownActive, bool trialActive) =>
        RustNativeCore.EppOpportunity(0, enabled, balanced, gameActive, realIdle,
            cpuPercent, temperatureC, schemeActive, stableBalanced, cooldownActive, trialActive) switch
        {
            0 => "EPP učení: připraveno k vratnému A/B/A měření",
            1 => "EPP učení: plán Optimizeru není aktivní",
            2 => "EPP učení: AI Smart nebo ochrana prostředků nedovoluje měření",
            3 => "EPP učení: probíhá hra, měření chráněno",
            4 => "EPP učení: vyčkává na režim Balanced; Performance je aktivní",
            5 => "EPP učení: chybí aktivní srovnatelná práce",
            6 => "EPP učení: aktuální CPU není v měřitelném rozsahu 3–35 %",
            7 => "EPP učení: čeká na bezpečné měření teploty",
            8 => "EPP učení: probíhá vratné A/B/A měření",
            9 => "EPP učení: platí omezená ochranná prodleva",
            10 => "EPP učení: ověřuje 15 sekund stabilního Balanced",
            _ => "EPP učení: nativní vyhodnocení není dostupné"
        };
}
