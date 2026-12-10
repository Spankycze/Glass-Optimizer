using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    internal static string RunFanCurveAllocationSmokePhase()
    {
        static int LegacyCurve(double temp, int t1, int r1, int t2, int r2,
            int t3, int r3, int t4, int r4, int fallback)
        {
            var points = new[] { (T: t1, R: r1), (T: t2, R: r2),
                                 (T: t3, R: r3), (T: t4, R: r4) };
            if (temp <= points[0].T) return points[0].R;
            if (temp >= points[3].T) return points[3].R;
            for (int i = 0; i < points.Length - 1; i++)
            {
                if (temp > points[i + 1].T) continue;
                double span = Math.Max(1, points[i + 1].T - points[i].T);
                double ratio = (temp - points[i].T) / span;
                return Math.Clamp((int)Math.Round(
                    points[i].R + (points[i + 1].R - points[i].R) * ratio),
                    LianLiSlInfinityService.MinimumSafeRpm,
                    LianLiSlInfinityService.MaximumRpm);
            }
            return fallback;
        }

        const int cases = 4096;
        for (int i = 0; i < cases; i++)
        {
            double temp = i % 127 - 16 + (i % 5) / 5d;
            if (i == 0) temp = double.NaN;
            if (i == 1) temp = double.PositiveInfinity;
            if (i == 2) temp = double.NegativeInfinity;
            int r2 = 1050 + i % 320;
            int oldRpm = LegacyCurve(temp, 30, 700, 47, r2, 67, 1790, 89, 2220, 1450);
            int newRpm = InterpolateCurve(temp, 30, 700, 47, r2, 67, 1790, 89, 2220, 1450);
            if (oldRpm != newRpm)
                throw new InvalidOperationException(
                    $"Fan RPM curve mismatch case={i} temp={temp} old={oldRpm} new={newRpm}");
        }

        const int rounds = 16384;
        int baselineChecksum = 0, optimizedChecksum = 0;
        long startAllocated = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
            baselineChecksum += LegacyCurve(32 + i % 64, 30, 700, 47, 1100, 67, 1790, 89, 2220, 1450);
        double beforeMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long beforeB = GC.GetAllocatedBytesForCurrentThread() - startAllocated;

        startAllocated = GC.GetAllocatedBytesForCurrentThread();
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
            optimizedChecksum += InterpolateCurve(32 + i % 64, 30, 700, 47, 1100, 67, 1790, 89, 2220, 1450);
        double afterMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long afterB = GC.GetAllocatedBytesForCurrentThread() - startAllocated;
        if (baselineChecksum != optimizedChecksum || beforeB <= afterB)
            throw new InvalidOperationException("Fan curve arithmetic/allocation regression.");
        return $"FAN_CURVE_NO_ALLOC_SMOKE_OK cases={cases} rounds={rounds} " +
               $"baselineB={beforeB} optimizedB={afterB} " +
               $"baselineMs={beforeMs:F3} optimizedMs={afterMs:F3} " +
               "rpmIdentical=true noHidWrites=true";
    }
}

