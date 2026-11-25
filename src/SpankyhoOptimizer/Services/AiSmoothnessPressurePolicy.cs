using System;

namespace SpankyhoOptimizer.Services;

internal static class AiSmoothnessPressurePolicy
{
    internal static string Evaluate(
        double usedRamPercent, double freeGib, double cpu, bool game,
        double? diskBusy = null, int sustainedDiskBusySamples = 0,
        double? diskLatencyMs = null, int sustainedDiskLatencySamples = 0,
        int sustainedLogicalCoreSamples = 0) =>
        RustNativeCore.TryAiSmoothnessEvaluate(
            usedRamPercent, freeGib, cpu, game, diskBusy, sustainedDiskBusySamples,
            diskLatencyMs, sustainedDiskLatencySamples, sustainedLogicalCoreSamples,
            out int state)
            ? StateName(state)
            : ManagedEvaluate(usedRamPercent, freeGib, cpu, game, diskBusy,
                sustainedDiskBusySamples, diskLatencyMs, sustainedDiskLatencySamples,
                sustainedLogicalCoreSamples);

    internal static bool ValidDiskLatencyPressure(
        double? busy, double? latencyMs, bool game) =>
        RustNativeCore.TryAiSmoothnessDiskLatencyPressure(busy, latencyMs, game, out bool pressure)
            ? pressure
            : ManagedValidDiskLatencyPressure(busy, latencyMs, game);

    private static string ManagedEvaluate(
        double usedRamPercent, double freeGiB, double cpu, bool game,
        double? diskBusy, int sustainedDiskBusySamples,
        double? diskLatencyMs, int sustainedDiskLatencySamples,
        int sustainedLogicalCoreSamples)
    {
        if (!double.IsFinite(usedRamPercent) || !double.IsFinite(freeGiB) ||
            !double.IsFinite(cpu) || usedRamPercent < 0 || usedRamPercent > 100 ||
            freeGiB < 0 || cpu < 0 || cpu > 100)
            return "Unknown";
        if (freeGiB < 1.5 || (usedRamPercent >= 92 && freeGiB < 4))
            return "Memory pressure";
        if (cpu >= 75)
            return "CPU pressure";
        if (AiLogicalCorePressurePolicy.IsSustained(sustainedLogicalCoreSamples))
            return "Single-core pressure";
        if (game)
            return "Gaming";
        if (diskBusy is >= 80 and <= 100 && sustainedDiskBusySamples >= 3)
            return "Disk pressure";
        if (ManagedValidDiskLatencyPressure(diskBusy, diskLatencyMs, game) &&
            sustainedDiskLatencySamples >= 3)
            return "Disk latency";
        return "Normal";
    }

    private static bool ManagedValidDiskLatencyPressure(
        double? busy, double? latencyMs, bool game) =>
        !game && busy is >= 5 and <= 100 &&
        latencyMs is >= 50 and <= 5000 &&
        double.IsFinite(busy.Value) && double.IsFinite(latencyMs.Value);

    private static string StateName(int state) => state switch
    {
        0 => "Unknown",
        1 => "Memory pressure",
        2 => "CPU pressure",
        3 => "Single-core pressure",
        4 => "Gaming",
        5 => "Disk pressure",
        6 => "Disk latency",
        7 => "Normal",
        _ => "Unknown"
    };
}
