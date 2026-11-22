using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Anti-oscillation protection for ordinary (not urgent) transitions of
/// the already-owned Spankyho power scheme. Never delays a game, confirmed
/// >=60% foreground CPU demand or thermal shutdown of Performance.
/// The dwell is stateful only in the existing FanAgent, with no new timers.
/// NativeCore-only: without the native core no dwell hold is applied.
/// </summary>
internal static class AiPowerTransitionHysteresisPolicy
{
    internal static readonly TimeSpan MinimumPerformanceDwell =
        TimeSpan.FromSeconds(18);
    internal static readonly TimeSpan BalancedRecoveryDwell =
        TimeSpan.FromSeconds(25);
    // A real user-input idle period can flicker when measured CPU crosses
    // the 10% idle threshold. Hold off ordinary reentry to avoid repeatedly
    // invoking powercfg for Idle(30/3) <-> Balanced(20/4) every few seconds.
    internal static readonly TimeSpan IdleReentryDwell =
        TimeSpan.FromSeconds(30);

    // AI-suggested low CPU alone is not permission to reduce performance
    // while the user is actively typing or moving the mouse. Exiting Idle is
    // never delayed: activity, gaming and thermal safety keep precedence.
    internal static bool AllowIdleEntry(
        bool realIdle, bool aiSuggestedIdle, bool userInputIdle,
        DateTime lastIdleExitUtc, DateTime nowUtc) =>
        RustNativeCore.TryAiPowerHysteresisAllowIdleEntry(
            realIdle, aiSuggestedIdle, userInputIdle, lastIdleExitUtc, nowUtc, out bool allow) && allow;

    internal static bool HoldPerformanceForBriefOrdinaryDip(
        DateTime lastChangeUtc, DateTime nowUtc,
        double cpuPercent, bool realIdle) =>
        RustNativeCore.TryAiPowerHysteresisHoldPerformance(
            lastChangeUtc, nowUtc, cpuPercent, realIdle, out bool hold) && hold;

    internal static bool HoldBalancedAfterRecentPerformanceExit(
        DateTime lastChangeUtc, DateTime nowUtc,
        double cpuPercent, double rawCpuPercent,
        bool gameActive, bool urgentPerformance) =>
        RustNativeCore.TryAiPowerHysteresisHoldBalanced(
            lastChangeUtc, nowUtc, cpuPercent, rawCpuPercent, gameActive, urgentPerformance,
            out bool hold) && hold;
}