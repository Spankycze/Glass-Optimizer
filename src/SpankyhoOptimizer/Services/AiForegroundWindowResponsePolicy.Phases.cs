using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Bounded WM_NULL response-time PROXY. It is not input-to-photon latency,
/// frame time, scheduling fairness or proof that Windows became faster.
/// Readings are only comparable for the same foreground PID and HWND.
/// </summary>
internal static partial class AiForegroundWindowResponsePolicy
{

    private static (DateTime Now, AdaptivePowerRuntimeStatus Power, Snapshot First, Snapshot Second, Window Baseline, Window Duplicated, Window Trial, Window Restored, Window NoisyBaseline) RunForegroundPolicyFixturesPhase()
    {
        DateTime now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var power = new AdaptivePowerRuntimeStatus(
            now.AddSeconds(-4), "Observation", 9, "", null, null, null, false, false,
            20, 2, "Interactive", "", "SearchIndexer", 4, "chrome",
            ForegroundProcessId: 501);
        var first = new Snapshot(now.AddSeconds(-60), 501, 12345, 3, "WM_NULL");
        var second = first with { ObservedUtc = now.AddSeconds(-30), RoundTripMs = 4 };
        Window baseline = AddDistinct(default, first, 501, now.AddMinutes(-2), now);
        baseline = AddDistinct(baseline, second, 501, now.AddMinutes(-2), now);
        Window duplicated = AddDistinct(baseline, second, 501, now.AddMinutes(-2), now);
        Window trial = AddDistinct(
            AddDistinct(default, first with { RoundTripMs = 19 }, 501,
                now.AddMinutes(-2), now),
            second with { RoundTripMs = 23 }, 501, now.AddMinutes(-2), now);
        Window restored = AddDistinct(
            AddDistinct(default, first, 501, now.AddMinutes(-2), now),
            second, 501, now.AddMinutes(-2), now);
        Window noisyBaseline = baseline with {
            MaximumMs = 65, MinimumMs = 1
        };
        return (now, power, first, second, baseline, duplicated, trial, restored, noisyBaseline);
    }

    private static void RunForegroundPolicyAssertionsPhase(DateTime now, AdaptivePowerRuntimeStatus power, Snapshot first, Snapshot second, Window baseline, Window duplicated, Window trial, Window restored, Window noisyBaseline)
    {
        if (!StableWindow(baseline) || StableWindow(noisyBaseline) ||
            SignificantRegression(noisyBaseline, trial) ||
            !WindowSwitched(second with {
                ObservedUtc = now.AddSeconds(-5), WindowHandle = 22222
            }, 501, 12345, now.AddMinutes(-1), now) ||
            WindowSwitched(second with {
                ObservedUtc = now.AddSeconds(-5), WindowHandle = 22222,
                ForegroundPid = 502
            }, 501, 12345, now.AddMinutes(-1), now) ||
            WindowSwitched(second with {
                ObservedUtc = now.AddMinutes(-4), WindowHandle = 22222
            }, 501, 12345, now.AddMinutes(-1), now) ||
            !IsCurrentDisplaySample(second with {
                Reason = "WM_NULL-roundtrip"
            }, 501, now) ||
            IsCurrentDisplaySample(second with {
                Reason = "WM_NULL-roundtrip"
            }, 502, now) ||
            IsCurrentDisplaySample(second with {
                Reason = "native-timeout-or-unavailable"
            }, 501, now) ||
            IsCurrentDisplaySample(second with {
                Reason = "WM_NULL-roundtrip",
                ObservedUtc = now.AddMinutes(-3)
            }, 501, now) ||
            !CanProbe(true, power, AiWorkloadClass.Interactive, now) ||
            CanProbe(false, power, AiWorkloadClass.Interactive, now) ||
            CanProbe(true, power, AiWorkloadClass.Game, now) ||
            CanProbe(true, power with { GameActive = true }, AiWorkloadClass.Interactive, now) ||
            CanProbe(true, power with { ForegroundProcessId = 0 }, AiWorkloadClass.Interactive, now) ||
            CanProbe(true, power with { ForegroundProcess = "SearchHost" }, AiWorkloadClass.Interactive, now) ||
            CanProbe(true, power with { UpdatedUtc = now.AddMinutes(-5) }, AiWorkloadClass.Interactive, now) ||
            baseline.Count != 2 || duplicated.Count != 2 ||
            !SignificantRegression(baseline, trial) ||
            SignificantRegression(baseline, restored) ||
            !NativeProbeFailedDuringTrial(second with {
                ObservedUtc = now.AddSeconds(-5), RoundTripMs = null,
                Reason = "native-timeout-or-unavailable"
            }, 501, now.AddMinutes(-1), now) ||
            NativeProbeFailedDuringTrial(second with {
                ObservedUtc = now.AddMinutes(-5), RoundTripMs = null,
                Reason = "native-timeout-or-unavailable"
            }, 501, now.AddMinutes(-6), now) ||
            NativeProbeFailedDuringTrial(second with {
                ObservedUtc = now.AddSeconds(-5), ForegroundPid = 502,
                RoundTripMs = null, Reason = "native-timeout-or-unavailable"
            }, 501, now.AddMinutes(-1), now) ||
            NativeProbeFailedDuringTrial(second with {
                ObservedUtc = now.AddSeconds(-5), RoundTripMs = null,
                Reason = "not-windows-or-invalid-pid"
            }, 501, now.AddMinutes(-1), now) ||
            AddDistinct(baseline, second with { ForegroundPid = 502 }, 501, now.AddMinutes(-2), now).Count != 2 ||
            AddDistinct(baseline, second with { WindowHandle = 22222, ObservedUtc = now.AddSeconds(-10) },
                501, now.AddMinutes(-2), now).Count != 2 ||
            AddDistinct(default, first with { RoundTripMs = null }, 501, now.AddMinutes(-2), now).Count != 0 ||
            AddDistinct(default, first, 501, now.AddSeconds(-20), now).Count != 0 ||
            AddDistinct(default, first with { ObservedUtc = now.AddMinutes(-5) },
                501, now.AddMinutes(-6), now).Count != 0 ||
            !ComparableAba(baseline, trial, restored) ||
            // A' with another mean is not a matching reference, even when
            // both A and A' separately meet StableWindow thresholds.
            !StableWindow(restored with {
                TotalMs = 46, MinimumMs = 22, MaximumMs = 24
            }) ||
            ComparableAba(baseline, trial, restored with {
                TotalMs = 46, MinimumMs = 22, MaximumMs = 24
            }) ||
            !Describe(baseline, trial, restored with {
                TotalMs = 46, MinimumMs = 22, MaximumMs = 24
            }).Contains("nesrovnatelné", StringComparison.Ordinal) ||
            ComparableAba(baseline, trial, restored with { WindowHandle = 999 }) ||
            ComparableAba(noisyBaseline, trial, restored) ||
            !Describe(baseline, trial, restored).Contains("ne input lag", StringComparison.Ordinal) ||
            !Describe(baseline, default, restored).Contains("nesrovnatelné", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "AI foreground response policy accepted stale/mismatched evidence or invented latency benefit.");
    }
}

