using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// A process with no comparable CPU counter is UNKNOWN, not observed at 0%.
/// An exact single process with a valid unchanged counter may truly be idle.
/// </summary>
internal static class AiProcessCpuEvidencePolicy
{
    internal static bool HasComparableCounter(bool readable, bool previousSeen,
        TimeSpan previousCpu, TimeSpan currentCpu, double windowSeconds,
        int logicalProcessors)
    {
        if (RustNativeCore.TryAiProcessCpuHasComparableCounter(
                readable, previousSeen, previousCpu, currentCpu, windowSeconds,
                logicalProcessors, out bool comparable))
            return comparable;
        return ManagedHasComparableCounter(readable, previousSeen, previousCpu,
            currentCpu, windowSeconds, logicalProcessors);
    }

    internal static bool HasRepresentativeCoverage(int comparableCount, int processCount)
    {
        if (RustNativeCore.TryAiProcessCpuHasRepresentativeCoverage(
                comparableCount, processCount, out bool representative))
            return representative;
        return ManagedHasRepresentativeCoverage(comparableCount, processCount);
    }

    internal static bool HasRepresentativeForegroundCoverage(
        int comparableCount, int processCount, bool foregroundComparable)
    {
        if (RustNativeCore.TryAiProcessCpuHasRepresentativeForegroundCoverage(
                comparableCount, processCount, foregroundComparable, out bool representative))
            return representative;
        return ManagedHasRepresentativeForegroundCoverage(
            comparableCount, processCount, foregroundComparable);
    }

    internal static double? Percent(int instances, bool counterComparable,
        double consumedCpuSeconds, double windowSeconds, int logicalProcessors)
    {
        if (RustNativeCore.TryAiProcessCpuPercent(
                instances, counterComparable, consumedCpuSeconds, windowSeconds,
                logicalProcessors, out double? percent))
            return percent;
        return ManagedPercent(instances, counterComparable, consumedCpuSeconds,
            windowSeconds, logicalProcessors);
    }

    private static bool ManagedHasComparableCounter(bool readable, bool previousSeen,
        TimeSpan previousCpu, TimeSpan currentCpu, double windowSeconds,
        int logicalProcessors)
    {
        if (!readable || !previousSeen || logicalProcessors <= 0 ||
            !double.IsFinite(windowSeconds) || windowSeconds <= 0 ||
            currentCpu < previousCpu)
            return false;
        double delta = (currentCpu - previousCpu).TotalSeconds;
        return delta >= 0 &&
            delta <= windowSeconds * logicalProcessors * 1.05d + 0.25d;
    }

    private static bool ManagedHasRepresentativeCoverage(int comparableCount, int processCount) =>
        processCount >= 8 && comparableCount >= 8 &&
        comparableCount <= processCount &&
        (long)comparableCount * 4 >= (long)processCount * 3;

    private static bool ManagedHasRepresentativeForegroundCoverage(
        int comparableCount, int processCount, bool foregroundComparable) =>
        foregroundComparable && ManagedHasRepresentativeCoverage(comparableCount, processCount);

    private static double? ManagedPercent(int instances, bool counterComparable,
        double consumedCpuSeconds, double windowSeconds, int logicalProcessors)
    {
        if (instances != 1 || !counterComparable || logicalProcessors <= 0 ||
            !double.IsFinite(consumedCpuSeconds) || consumedCpuSeconds < 0 ||
            !double.IsFinite(windowSeconds) || windowSeconds <= 0)
            return null;
        return Math.Round(Math.Clamp(
            consumedCpuSeconds / windowSeconds * 100d / logicalProcessors, 0d, 100d), 2);
    }
}
