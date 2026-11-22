using System;

namespace SpankyhoOptimizer.Services;

public static class AiSmartLearningPolicy
{
    public static TimeSpan MinimumSampleInterval(AiWorkloadClass workload) =>
        RustNativeCore.SmartLearningInterval(0, workload);

    public static bool IsSampleDue(
        DateTime lastSampleUtc,
        AiWorkloadClass lastWorkload,
        AiWorkloadClass workload,
        DateTime nowUtc) =>
        RustNativeCore.SmartLearningDue(0, true, lastSampleUtc, lastWorkload, workload, nowUtc);

    public static TimeSpan PersistenceInterval(AiWorkloadClass workload) =>
        RustNativeCore.SmartLearningInterval(1, workload);

    public static bool IsPersistenceDue(
        bool dirty,
        DateTime lastPersistUtc,
        AiWorkloadClass workload,
        DateTime nowUtc) =>
        RustNativeCore.SmartLearningDue(1, dirty, lastPersistUtc, workload, workload, nowUtc);
}
