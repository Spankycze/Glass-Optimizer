using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

internal static partial class AiMaintenanceOpportunityPolicy
{

    private static void CheckQuietMedianCases(DateTime now)
    {
        var samples = new Queue<AiBackgroundLoadSample>();
        for (int i = 0; i < 4; i++)
            AiBackgroundPerformancePolicy.AddSample(
                samples, comparable: true, 1.5 + i * 0.05, now.AddSeconds(i * 40));
        // Live four-sample median is allocation-free and matches even/odd semantics.
        if (Math.Abs(AiBackgroundPerformancePolicy.MedianLoad(samples) - 1.575) > 0.00001 ||
            !double.IsNaN(AiBackgroundPerformancePolicy.MedianLoad(new Queue<AiBackgroundLoadSample>())))
            throw new InvalidOperationException("Quiet CPU median calculation regressed.");
        bool stableEarlier = AiBackgroundPerformancePolicy.HasStableMeasuredPressure(samples);
        var less = new Queue<AiBackgroundLoadSample>(samples);
        less.Dequeue();
        if (!stableEarlier || AiBackgroundPerformancePolicy.HasStableMeasuredPressure(less))
            throw new InvalidOperationException("Faster quiet background window lost stable/noisy evidence.");
    }

    private static AiWorkloadClass ClassifyWorkloadCases()
    {
        // The actual workload classifier may identify stable work done by
        // a background process while the user is not technically idle.
        // Do not reject that 3-5% CPU evidence; NEVER grant this to an
        // interactive, unknown or gaming workload.
        AiWorkloadClass classified = AiWorkloadContextPolicy.Classify(
            false, false, "chrome", "SearchIndexer", 4.2, 4.4);
        if (AiWorkloadContextPolicy.Classify(false, false, null, "SearchIndexer", 38, 42)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, null, null, 0, 2)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, true, null, null, 0, 2)
                != AiWorkloadClass.Idle ||
            AiWorkloadContextPolicy.Classify(true, false, null, null, 0, 30)
                != AiWorkloadClass.Game)
            throw new InvalidOperationException("Unknown foreground must not imply idle/background automation.");
        if (AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", double.NaN, 4)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", 5, double.NaN)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", -1, 4)
                != AiWorkloadClass.Unknown ||
            AiWorkloadContextPolicy.Classify(false, false, "chrome", "SearchIndexer", 5, 101)
                != AiWorkloadClass.Unknown)
            throw new InvalidOperationException("Invalid CPU telemetry permitted AI background trial.");
        if (AiWorkloadContextPolicy.Classify(false, false, "Editor.exe-helper", "Editor-helper", 4, 4)
                != AiWorkloadClass.Background ||
            AiWorkloadContextPolicy.Classify(false, false, "Editor.EXE", "Editor", 4, 4)
                != AiWorkloadClass.Interactive)
            throw new InvalidOperationException("Process identity normalization confused embedded .exe with suffix.");
        return classified;
    }

    private static void CheckUnknownWorkloadContext(DateTime now)
    {
        AiSharedDecisionContext unknown = AiSharedDecisionContextService.Update(
            AiWorkloadClass.Unknown, false, false, 40, null, now);
        if (unknown.Confidence != 0 || unknown.AllowBackgroundMutation ||
            unknown.Reason != "unknown workload")
            throw new InvalidOperationException("Unknown AI workload reported actionable confidence.");
    }

    private static void CheckBackgroundEvidenceCases(DateTime now, AiWorkloadClass classified)
    {
        var backgroundEvidence = new Queue<AiBackgroundLoadSample>();
        for (int i = 0; i < 4; i++)
        {
            double cpu = 3.8 + i * 0.1;
            AiBackgroundPerformancePolicy.AddSample(backgroundEvidence,
                AiBackgroundPerformancePolicy.IsComparableQuietSample(
                    false, false, cpu, classified),
                cpu, now.AddSeconds(i * 40));
        }
        if (classified != AiWorkloadClass.Background ||
            !AiBackgroundPerformancePolicy.HasStableMeasuredPressure(backgroundEvidence) ||
            !AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(false, false, 4.5) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Interactive) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 4.5, AiWorkloadClass.Unknown) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                true, false, 4.5, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, 5.1, AiWorkloadClass.Background) ||
            AiBackgroundPerformancePolicy.IsComparableQuietSample(
                false, false, double.NaN, AiWorkloadClass.Background) ||
            WindowStatus(true, true, true, true, true, false, true)
                != "READY: safe measurable background candidate scan" ||
            WindowStatus(true, true, true, true, true, false, true, false)
                != "WAIT: fresh CPU/workload telemetry" ||
            WindowStatus(false, true, true, true, true, false, true, false)
                != "OFF: AI disabled" ||
            !WindowStatus(true, false, true, true, true, false, true).StartsWith("ACTIVE:", StringComparison.Ordinal) ||
            !WindowStatus(true, true, true, false, true, false, true).Contains("recovery") ||
            !WindowStatus(true, true, true, true, true, false, false).Contains("baseline") ||
            !WindowStatus(true, true, true, true, true, true, true).StartsWith("VERIFY:", StringComparison.Ordinal) ||
            !WindowStatus(false, true, true, true, true, false, true).StartsWith("OFF:", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Workload-aware 3-5% background opportunities or truthful gate reasons regressed.");
    }

    private static void CheckNoiseStabilityCases(DateTime now)
    {
        var noise = new Queue<AiBackgroundLoadSample>();
        foreach ((int seconds, double load) in new[] { (0, 0.8), (40, 0.9), (80, 1.0), (120, 3.4) })
            AiBackgroundPerformancePolicy.AddSample(noise, true, load, now.AddSeconds(seconds));
        if (AiBackgroundPerformancePolicy.HasStableMeasuredPressure(noise) ||
            ObservationSeconds(180, "service") != 120 ||
            ObservationSeconds(180, "task") != 90 ||
            ObservationSeconds(180, "driver") != 180 ||
            ObservationSeconds(240, "task") != 240 ||
            DiscoveryInterval("service", 5) != TimeSpan.FromSeconds(30) ||
            DiscoveryInterval("task", 5) != TimeSpan.FromSeconds(45) ||
            DiscoveryInterval("service", 10) != TimeSpan.FromSeconds(60) ||
            DiscoveryInterval("task", 10) != TimeSpan.FromSeconds(90) ||
            DiscoveryInterval("task", 70) != TimeSpan.FromMinutes(3) ||
            DiscoveryInterval("service", -1) != TimeSpan.FromMinutes(2) ||
            DiscoveryInterval("task", double.NaN) != TimeSpan.FromMinutes(3))
            throw new InvalidOperationException("AI opportunity policy exceeded conservative scan limits.");
    }

}
