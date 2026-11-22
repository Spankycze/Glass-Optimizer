using System;

namespace SpankyhoOptimizer.Services;

public static class AiSelfOptimizationPolicy
{
    public static double ComputePressureScore(
        double cpuEwmaPercent,
        double workingSetEwmaMb,
        int threads,
        int handles,
        double ramGrowthMbPerMinute,
        double handleGrowthPerMinute) =>
        RustNativeCore.SelfPressureScore(cpuEwmaPercent, workingSetEwmaMb, threads,
            handles, ramGrowthMbPerMinute, handleGrowthPerMinute);

    internal static bool RequiresEwmaReset(double cpu, double workingSet,
        double ramGrowth, double handleGrowth) =>
        RustNativeCore.SelfRequiresEwmaReset(cpu, workingSet, ramGrowth, handleGrowth);

    public static bool IsPressured(
        double pressureScore,
        double managedMemoryMb,
        double ramGrowthMbPerMinute,
        double handleGrowthPerMinute) =>
        RustNativeCore.SelfIsPressured(pressureScore, managedMemoryMb,
            ramGrowthMbPerMinute, handleGrowthPerMinute);

    public static bool IsCalm(
        double pressureScore,
        double managedMemoryMb,
        double ramGrowthMbPerMinute,
        double handleGrowthPerMinute) =>
        RustNativeCore.SelfIsCalm(pressureScore, managedMemoryMb,
            ramGrowthMbPerMinute, handleGrowthPerMinute);

    internal static int SamplingIntervalMilliseconds(AiWorkloadClass workload) =>
        RustNativeCore.SelfSamplingIntervalMilliseconds(workload);

    public static TimeSpan SamplingInterval(AiWorkloadClass workload) =>
        TimeSpan.FromMilliseconds(SamplingIntervalMilliseconds(workload));

    public static bool RequiresFreshBaseline(
        DateTime lastSampleUtc, DateTime nowUtc, bool? previouslyEnabled) =>
        RustNativeCore.SelfRequiresFreshBaseline(lastSampleUtc, nowUtc, previouslyEnabled);

    internal static bool TryMonotonicElapsedMilliseconds(
        long previousTicks, long currentTicks, long frequency, out double elapsedMs) =>
        RustNativeCore.SelfTryMonotonicElapsedMilliseconds(previousTicks, currentTicks, frequency, out elapsedMs);

    internal static bool RequiresMonotonicBaseline(
        long previousTicks, long currentTicks, long frequency, bool? previouslyEnabled) =>
        RustNativeCore.SelfRequiresMonotonicBaseline(previousTicks, currentTicks, frequency, previouslyEnabled);

    internal static bool TryProcessCpuPercent(
        TimeSpan previousCpu, TimeSpan currentCpu,
        double elapsedMs, int logicalProcessors, out double percent) =>
        RustNativeCore.SelfTryProcessCpuPercent(previousCpu, currentCpu, elapsedMs, logicalProcessors, out percent);

    internal static double BlendEwma(
        double previous, double observed, double previousWeight, bool initialized) =>
        RustNativeCore.SelfBlendEwma(previous, observed, previousWeight, initialized);

    public static int ApplyWorkloadFloor(int intervalSeconds, AiWorkloadClass workload) =>
        RustNativeCore.SelfApplyWorkloadFloor(intervalSeconds, workload);

    public static string State(
        double pressureScore,
        int maintenanceIntervalSeconds,
        double ramGrowthMbPerMinute,
        double handleGrowthPerMinute) =>
        RustNativeCore.SelfState(pressureScore, maintenanceIntervalSeconds,
            ramGrowthMbPerMinute, handleGrowthPerMinute) switch
        {
            1 => "Rostoucí režie",
            2 => "Omezuji vlastní údržbu",
            3 => "Méně časté kontroly",
            4 => "Průběžná automatická optimalizace",
            _ => "Čekám na platnou telemetrii"
        };
}
