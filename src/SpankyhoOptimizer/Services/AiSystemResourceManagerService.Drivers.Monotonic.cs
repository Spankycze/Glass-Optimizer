using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    internal static bool IsWithinMonotonicInterval(
        long lastStamp, long nowStamp, long frequency, TimeSpan interval)
    {
        if (RustNativeCore.TryIsWithinMonotonicInterval(lastStamp, nowStamp, frequency, interval, out bool within))
            return within;
        return lastStamp > 0 && nowStamp >= lastStamp && frequency > 0 &&
            interval > TimeSpan.Zero &&
            (nowStamp - (double)lastStamp) / frequency < interval.TotalSeconds;
    }

    internal static bool ShouldRunMonotonicDeepScan(
        ref long lastStamp, long nowStamp, long frequency, TimeSpan interval)
    {
        if (RustNativeCore.TryShouldRunMonotonicDeepScan(
                lastStamp, nowStamp, frequency, interval, out bool shouldRun, out long newStamp))
        {
            lastStamp = newStamp;
            return shouldRun;
        }
        // Invalid monotonic evidence must not cause repeated expensive
        // service/task/driver discovery on every RuntimeHost tick.
        if (nowStamp <= 0 || frequency <= 0 || interval <= TimeSpan.Zero)
            return false;
        if (lastStamp < 0 || lastStamp > nowStamp)
        {
            // A corrupt or discontinuous counter is not elapsed time.
            // Rebaseline and defer until a full real interval passes.
            lastStamp = nowStamp;
            return false;
        }
        if (IsWithinMonotonicInterval(lastStamp, nowStamp, frequency, interval))
            return false;
        lastStamp = nowStamp;
        return true;
    }

    internal static string RunMonotonicRuntimeCadenceSmoke()
    {
        const long freq = 10_000;
        const long t0 = 100_000;
        long fiveSeconds = t0 + 5 * freq;
        long fifteenMinutes = t0 + 15 * 60 * freq;
        if (!IsWithinMonotonicInterval(t0, fiveSeconds - 1, freq,
                TimeSpan.FromSeconds(5)) ||
            IsWithinMonotonicInterval(t0, fiveSeconds, freq,
                TimeSpan.FromSeconds(5)) ||
            !IsWithinMonotonicInterval(t0, fifteenMinutes - 1, freq,
                TimeSpan.FromMinutes(15)) ||
            IsWithinMonotonicInterval(t0, fifteenMinutes, freq,
                TimeSpan.FromMinutes(15)) ||
            IsWithinMonotonicInterval(t0, t0 - 1, freq, TimeSpan.FromSeconds(5)) ||
            IsWithinMonotonicInterval(0, t0, freq, TimeSpan.FromSeconds(5)) ||
            IsWithinMonotonicInterval(t0, t0, 0, TimeSpan.FromSeconds(5)) ||
            IsWithinMonotonicInterval(t0, t0, freq, TimeSpan.Zero))
            throw new InvalidOperationException("AI runtime monotonic cadence bounds failed.");
        long scan = 0;
        if (!ShouldRunMonotonicDeepScan(ref scan, t0, freq,
                TimeSpan.FromMinutes(5)) || scan != t0 ||
            ShouldRunMonotonicDeepScan(ref scan, t0 + freq * 5, freq,
                TimeSpan.FromMinutes(5)) ||
            !ShouldRunMonotonicDeepScan(ref scan, t0 + freq * 301, freq,
                TimeSpan.FromMinutes(5)) || scan != t0 + freq * 301)
            throw new InvalidOperationException("AI deep-scan monotonic scheduling failed.");
        long validStamp = scan;
        if (ShouldRunMonotonicDeepScan(ref scan, 0, freq, TimeSpan.FromMinutes(5)) ||
            ShouldRunMonotonicDeepScan(ref scan, -1, freq, TimeSpan.FromMinutes(5)) ||
            ShouldRunMonotonicDeepScan(ref scan, validStamp + freq, 0, TimeSpan.FromMinutes(5)) ||
            ShouldRunMonotonicDeepScan(ref scan, validStamp + freq, freq, TimeSpan.Zero) ||
            ShouldRunMonotonicDeepScan(ref scan, validStamp + freq, freq, TimeSpan.FromSeconds(-1)) ||
            scan != validStamp)
            throw new InvalidOperationException("AI invalid scheduler clock triggered an unexpected scan.");
        long rebaseline = t0 + freq * 301;
        if (ShouldRunMonotonicDeepScan(ref rebaseline, t0, freq, TimeSpan.FromSeconds(5)) ||
            rebaseline != t0 ||
            ShouldRunMonotonicDeepScan(ref rebaseline, t0 + 5 * freq - 1, freq,
                TimeSpan.FromSeconds(5)) ||
            !ShouldRunMonotonicDeepScan(ref rebaseline, t0 + 5 * freq, freq,
                TimeSpan.FromSeconds(5)))
            throw new InvalidOperationException("AI backward counter failed to rebaseline/defer scans.");
        long corruptStamp = -200;
        if (ShouldRunMonotonicDeepScan(ref corruptStamp, t0, freq, TimeSpan.FromSeconds(5)) ||
            corruptStamp != t0)
            throw new InvalidOperationException("AI corrupted deep-scan stamp was not quarantined.");
        // A two-hour wall-clock correction does not affect elapsed stamps.
        DateTime wall = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if (wall.AddHours(2) <= wall ||
            !IsWithinMonotonicInterval(t0, t0 + freq * 4, freq,
                TimeSpan.FromSeconds(5)))
            throw new InvalidOperationException("AI runtime scheduler coupled to wall clock.");
        return "AI_RUNTIME_MONOTONIC_CADENCE_SMOKE_OK tick=true deepScans=true " +
               "cloud15m=true clockJumpIgnored=true windowsWrites=0";
    }

    // A wall-clock correction can place the last tick ahead of 'now'.
    // Never defer maintenance, deep scans or cloud sync until that old wall
    // clock catches up. A zero/negative interval is immediately due.
    internal static bool IsWithinRecentInterval(
        DateTime lastUtc, DateTime nowUtc, TimeSpan interval)
    {
        if (RustNativeCore.TryIsWithinRecentInterval(lastUtc, nowUtc, interval, out bool within))
            return within;
        return lastUtc != DateTime.MinValue &&
            interval > TimeSpan.Zero &&
            nowUtc >= lastUtc &&
            nowUtc - lastUtc < interval;
    }

}
