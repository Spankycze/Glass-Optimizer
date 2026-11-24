param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Rounds = 200000,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

public static class FanCurveProbe
{
    private const string Dll = @"$NativePath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_fan_curve_interpolate(
        double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_fan_target_temperature_rpm(
        int currentRpm, double temperature, int targetC, double trendPerTick);

    private static int Segment(double temperature, int fromT, int fromR, int toT, int toR)
    {
        double span = Math.Max(1, toT - fromT);
        double t = (temperature - fromT) / span;
        return Math.Clamp((int)Math.Round(fromR + (toR - fromR) * t), 500, 2100);
    }

    public static int ManagedCurve(double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback)
    {
        if (temperature <= t1) return r1;
        if (temperature >= t4) return r4;
        if (!(temperature > t2)) return Segment(temperature, t1, r1, t2, r2);
        if (!(temperature > t3)) return Segment(temperature, t2, r2, t3, r3);
        if (!(temperature > t4)) return Segment(temperature, t3, r3, t4, r4);
        return fallback;
    }

    public static int ManagedTarget(int currentRpm, double temperature, int targetC, double trendPerTick)
    {
        const int minimum = 1620;
        targetC = Math.Clamp(targetC, 50, 85);
        currentRpm = Math.Clamp(currentRpm, minimum, 2100);
        double delta = temperature - targetC;
        int step = delta switch
        {
            >= 6 => 350,
            >= 3 => 250,
            >= 1 => 150,
            >= 0 => 100,
            <= -10 => -120,
            <= -7 => -100,
            <= -4 => -75,
            _ => 0
        };
        if (trendPerTick >= 0.8) step += 150;
        else if (trendPerTick >= 0.4) step += 75;
        else if (trendPerTick <= -0.8 && step < 0) step = (int)Math.Ceiling(step * 0.5);
        return Math.Clamp(currentRpm + step, minimum, 2100);
    }

    public static string Verify(int rounds)
    {
        int curveCases = 0;
        int curveDiffs = 0;
        for (int i = 0; i < 65536; i++)
        {
            int t1 = Math.Clamp(25 + (i * 7) % 101, 25, 70);
            int t2 = Math.Clamp(Math.Max(30 + (i * 11) % 96, t1 + 5), 30, 80);
            int t3 = Math.Clamp(Math.Max(40 + (i * 13) % 96, t2 + 5), 40, 90);
            int t4 = Math.Clamp(Math.Max(50 + (i * 17) % 96, t3 + 5), 50, 100);
            int r1 = Math.Clamp(500 + (i * 19) % 1701, 500, 2100);
            int r2 = Math.Clamp(500 + (i * 23) % 1701, 500, 2100);
            int r3 = Math.Clamp(500 + (i * 29) % 1701, 500, 2100);
            int r4 = Math.Clamp(500 + (i * 31) % 1701, 500, 2100);
            int fallback = Math.Clamp(500 + (i * 37) % 1701, 500, 2100);
            double temperature = t1 - 10 + (i % 257) / 2.0;
            if (i % 257 == 0) temperature = t1;
            else if (i % 257 == 1) temperature = t2;
            else if (i % 257 == 2) temperature = t3;
            else if (i % 257 == 3) temperature = t4;
            else if (i % 257 == 4) temperature = (t1 + t2) / 2.0;
            else if (i % 257 == 5) temperature = (t2 + t3) / 2.0;
            else if (i % 257 == 6) temperature = (t3 + t4) / 2.0;
            if (i == 0) temperature = double.NaN;
            else if (i == 1) temperature = double.PositiveInfinity;
            else if (i == 2) temperature = double.NegativeInfinity;
            int expected = ManagedCurve(temperature, t1, r1, t2, r2, t3, r3, t4, r4, fallback);
            int actual = spanky_fan_curve_interpolate(temperature, t1, r1, t2, r2, t3, r3, t4, r4, fallback);
            curveCases++;
            if (expected != actual)
            {
                if (curveDiffs++ < 8)
                    Console.WriteLine($"CURVE_DIFF i={i} temp={temperature:R} points={t1},{t2},{t3},{t4} rpm={r1},{r2},{r3},{r4} expected={expected} actual={actual}");
            }
        }

        int[] currents = { int.MinValue, 0, 1619, 1620, 1800, 2100, 2101, int.MaxValue };
        int[] targets = { 40, 50, 65, 85, 90 };
        double[] temperatures = { double.NaN, double.NegativeInfinity, -20, 39.5, 40, 41, 50, 55, 56, 57, 58, 60, 65, 68, 71, 75, 85, 95, double.PositiveInfinity };
        double[] trends = { double.NaN, double.NegativeInfinity, -0.8, -0.4, 0, 0.4, 0.8, double.PositiveInfinity };
        int targetCases = 0;
        int targetDiffs = 0;
        foreach (int current in currents)
        foreach (int target in targets)
        foreach (double temperature in temperatures)
        foreach (double trend in trends)
        {
            int expected = ManagedTarget(current, temperature, target, trend);
            int actual = spanky_fan_target_temperature_rpm(current, temperature, target, trend);
            targetCases++;
            if (expected != actual)
            {
                if (targetDiffs++ < 8)
                    Console.WriteLine($"TARGET_DIFF current={current} temp={temperature:R} target={target} trend={trend:R} expected={expected} actual={actual}");
            }
        }

        int managedChecksum = 0;
        int nativeChecksum = 0;
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
            managedChecksum += ManagedCurve(32 + i % 64, 30, 700, 47, 1100, 67, 1790, 89, 2220, 1450);
        double managedMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        for (int i = 0; i < rounds; i++)
            nativeChecksum += spanky_fan_curve_interpolate(32 + i % 64, 30, 700, 47, 1100, 67, 1790, 89, 2220, 1450);
        double nativeMs = sw.Elapsed.TotalMilliseconds;
        if (managedChecksum != nativeChecksum)
            throw new InvalidOperationException("Fan curve benchmark checksum mismatch.");
        return $"curveCases={curveCases} curveDiffs={curveDiffs} targetCases={targetCases} targetDiffs={targetDiffs} rounds={rounds} managedMs={managedMs:F3} nativeMs={nativeMs:F3} checksum={nativeChecksum}";
    }
}
"@

$abi = [FanCurveProbe]::spanky_native_version()
if ($abi -lt 0x000D4400) { throw "Native ABI 0x$('{0:X8}' -f $abi) is below 0x000D4400." }
$result = [FanCurveProbe]::Verify($Rounds)
if ($result -match 'Diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"FAN_CURVE_NATIVE_OK $result"
