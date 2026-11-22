namespace SpankyhoOptimizer.Services;

public enum AiWorkloadClass
{
    Unknown,
    Idle,
    Background,
    Interactive,
    Game
}

public static class AiWorkloadContextPolicy
{
    // NativeCore-only decision core: without the native library the workload
    // stays Unknown (fail closed), never a managed re-implementation.
    public static AiWorkloadClass Classify(
        bool gameActive,
        bool realIdle,
        string? foregroundProcess,
        string? topCpuProcess,
        double topCpuPercent,
        double totalLoadPercent) =>
        RustNativeCore.TryAiClassifyWorkload(
            gameActive, realIdle, foregroundProcess, topCpuProcess,
            topCpuPercent, totalLoadPercent, out int workload)
            ? (AiWorkloadClass)workload
            : AiWorkloadClass.Unknown;

    public static bool RequiresConservativePerformanceThreshold(AiWorkloadClass workload) =>
        RustNativeCore.TryAiWorkloadFlags((int)workload, out int flags)
            ? (flags & 1) != 0
            : true;
}
