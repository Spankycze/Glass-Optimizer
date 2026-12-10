using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiSchedulerAutoEvidenceService
{

    private static (double P95Ms, int Samples, bool HighResolution) MeasureWakeLatencyPhase(
        Func<bool>? mayContinue)
    {
        // TIMER_MODIFY_STATE | SYNCHRONIZE = 0x00100002: least required access.
        // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2; no timer resolution tweak.
        bool nativeTimer = RustNativeCore.TryCreateHighResolutionWaitableTimer(out nint timer);
        if (!nativeTimer)
        {
            timer = CreateWaitableTimerEx(0, null, 0x2, 0x00100002);
            if (timer == 0)
                return (0, 0, false);
        }
        try
        {
            var jitter = new List<double>(WakeSampleCount);
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < WakeSampleCount; i++)
            {
                // Bound total native wait time during abnormal OS scheduling
                // pressure; incomplete evidence can never block AI mutations.
                if (!WithinWakeProbeBudget(Stopwatch.GetElapsedTime(started).TotalMilliseconds) ||
                    mayContinue is not null && !mayContinue())
                    break;
                // Negative due time is relative, in 100ns ticks.
                long due = -50_000;
                long before = Stopwatch.GetTimestamp();
                bool scheduled = nativeTimer
                    ? RustNativeCore.TrySetWaitableTimer(timer, ref due)
                    : SetWaitableTimer(timer, ref due, 0, 0, 0, false);
                if (!scheduled)
                    break;
                bool signaled = nativeTimer
                    ? RustNativeCore.TryWaitWaitableTimer(timer, 60)
                    : WaitForSingleObject(timer, 60) == 0;
                if (!signaled)
                    break;
                if (mayContinue is not null && !mayContinue())
                    break;
                double elapsedMs = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
                if (!double.IsFinite(elapsedMs) || elapsedMs < 0 || elapsedMs >= 60)
                    break;
                jitter.Add(Math.Max(0, elapsedMs - RequestedWakeMs));
            }
            if (!HasCompleteBoundedWakeEvidence(jitter.Count,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds))
                // A completed but over-budget sample is NOT 16 valid samples.
                return (0, jitter.Count == WakeSampleCount ? 0 : jitter.Count, true);
            jitter.Sort();
            return (Percentile95Sorted(jitter), jitter.Count, true);
        }
        finally
        {
            if (nativeTimer)
                _ = RustNativeCore.TryCloseWaitableTimer(timer);
            else
                _ = CloseHandle(timer);
        }
    }
}

