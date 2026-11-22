using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Revalidates the SAME current-FanAgent self-performance sample before
/// allowing autonomous Windows changes. NativeCore-only: without the native
/// core no overhead sample is trusted (fail closed).
/// </summary>
internal static class AiCurrentSelfHealthEvidencePolicy
{
    internal static bool HasTrustedOverheadSample(AiSelfOptimizationHealth? health, DateTime nowUtc) =>
        health is not null &&
        RustNativeCore.TryAiTrustedOverhead(
            true, health.Enabled, health.UpdatedUtc.Ticks, nowUtc.Ticks,
            health.ProcessCpuPercent, health.WorkingSetMb, health.ManagedMemoryMb,
            health.PressureScore, health.Threads, health.Handles,
            health.MaintenanceIntervalSeconds, health.State, out bool trusted) &&
        trusted;
}