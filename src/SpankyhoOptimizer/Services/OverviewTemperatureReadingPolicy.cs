using System;
using System.Linq;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Shared sanity/freshness checks for the visible Overview sensor card.
/// Never fabricate temperature or fan readings when the provider is absent.
/// </summary>
internal static class OverviewTemperatureReadingPolicy
{
    // The privileged bridge can be starting during first paint. Retry twice
    // in the first eight seconds, then retain the existing 16-second cadence.
    // This does not add a timer, process or background sampling thread.
    internal static bool ShouldRead(int activeTick) =>
        RustNativeCore.TryOverviewTemperatureShouldRead(activeTick, out bool read)
            ? read
            : ManagedShouldRead(activeTick);

    internal static double? ValidTemperature(double? temperature) =>
        RustNativeCore.TryOverviewTemperatureValid(temperature, out double? valid)
            ? valid
            : ManagedValidTemperature(temperature);

    internal static bool IsFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan maxAge) =>
        RustNativeCore.TryTemperatureReadingFresh(updatedUtc, nowUtc, maxAge, out bool fresh)
            ? fresh
            : ManagedIsFresh(updatedUtc, nowUtc, maxAge);

    internal static double? SelectCpu(double? bridge, double? fanAgent) =>
        RustNativeCore.TryOverviewTemperatureSelectCpu(bridge, fanAgent, out double? selected)
            ? selected
            : ManagedValidTemperature(bridge) ?? ManagedValidTemperature(fanAgent);

    internal static int? AverageActiveFanRpm(int[]? rpms) =>
        RustNativeCore.TryOverviewAverageActiveFanRpm(rpms, out int? average)
            ? average
            : ManagedAverageActiveFanRpm(rpms);

    internal static int AvailableSensorCount(double? cpu, double? gpu, double? board) =>
        RustNativeCore.TryOverviewTemperatureSensorCount(cpu, gpu, board, out int count)
            ? count
            : ManagedAvailableSensorCount(cpu, gpu, board);

    private static bool ManagedShouldRead(int activeTick) =>
        activeTick >= 0 && (activeTick is 0 or 2 or 4 || activeTick % 8 == 0);

    private static double? ManagedValidTemperature(double? temperature) =>
        temperature is { } value && double.IsFinite(value) &&
        value > 5 && value < 125 ? value : null;

    private static bool ManagedIsFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan maxAge) =>
        updatedUtc <= nowUtc.AddSeconds(2) &&
        nowUtc - updatedUtc >= TimeSpan.FromSeconds(-2) &&
        nowUtc - updatedUtc <= maxAge;

    private static int? ManagedAverageActiveFanRpm(int[]? rpms)
    {
        if (rpms is not { Length: > 0 }) return null;
        int sum = 0, active = 0;
        foreach (int rpm in rpms)
        {
            if (rpm is <= 0 or > 6000) continue;
            sum += rpm;
            active++;
        }
        return active == 0 ? null : (int)Math.Round((double)sum / active);
    }

    private static int ManagedAvailableSensorCount(double? cpu, double? gpu, double? board) =>
        (ManagedValidTemperature(cpu).HasValue ? 1 : 0) +
        (ManagedValidTemperature(gpu).HasValue ? 1 : 0) +
        (ManagedValidTemperature(board).HasValue ? 1 : 0);
}
