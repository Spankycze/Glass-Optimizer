using System;

namespace SpankyhoOptimizer.Services;

public static class AiSharedWorkloadPolicy
{
    // NativeCore-only resolution; without the core only a genuinely idle,
    // near-zero-load machine resolves to Idle, everything else stays Unknown.
    public static AiWorkloadClass Resolve(
        AdaptivePowerRuntimeStatus? status,
        bool realIdle,
        double loadPercent,
        DateTime nowUtc)
    {
        if (RustNativeCore.TryAiWorkloadResolve(
                status is not null,
                status?.UpdatedUtc.Ticks ?? 0,
                (byte)(status?.UpdatedUtc.Kind ?? DateTimeKind.Unspecified),
                status?.GameActive ?? false,
                status?.Workload,
                status?.RealIdle ?? false,
                status?.ForegroundProcessId ?? 0,
                status?.ForegroundWindowHandle ?? 0,
                status?.ForegroundProcess,
                status?.TopCpuProcessPercent ?? 0,
                status?.ProcessCpuObservedUtc.Ticks ?? 0,
                (byte)(status?.ProcessCpuObservedUtc.Kind ?? DateTimeKind.Unspecified),
                realIdle, loadPercent, nowUtc.Ticks, (byte)nowUtc.Kind, out int resolved))
            return (AiWorkloadClass)resolved;
        return realIdle && double.IsFinite(loadPercent) && loadPercent <= 3
            ? AiWorkloadClass.Idle
            : AiWorkloadClass.Unknown;
    }

    // NativeCore-only predicates; fail closed toward no automation and
    // interaction sensitivity when the native decision core is unavailable.
    public static bool AllowsBackgroundAutomation(AiWorkloadClass workload) =>
        RustNativeCore.TryAiWorkloadFlags((int)workload, out int flags) && (flags & 2) != 0;

    public static bool IsInteractionSensitive(AiWorkloadClass workload) =>
        !Enum.IsDefined(workload) ? false :
        !RustNativeCore.TryAiWorkloadFlags((int)workload, out int flags) || (flags & 4) != 0;
}