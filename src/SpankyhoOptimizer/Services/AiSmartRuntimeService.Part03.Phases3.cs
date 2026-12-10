using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{

    internal static AiSmartRuntimeModel SanitizeModelPhase(AiSmartRuntimeModel model, DateTime now, RustNativeCore.SmartBaseline global, DateTime updated, Dictionary<string, AiSmartWorkloadBaseline>? workloads)
    {
        if (model.Workloads != null)
        {
            workloads = new Dictionary<string, AiSmartWorkloadBaseline>(
                StringComparer.OrdinalIgnoreCase);

            foreach ((string key, AiSmartWorkloadBaseline baseline) in model.Workloads)
            {
                AiWorkloadClass workload = RustNativeCore.SmartWorkloadKey(key);
                if (workload == AiWorkloadClass.Unknown)
                    continue;
                var value = RustNativeCore.SmartBaselineOf(baseline);
                if (!RustNativeCore.SmartSanitize(ref value, workload: true, present: baseline is not null, now: now))
                    continue;
                workloads[WorkloadKey(workload)] = RustNativeCore.SmartLearnedRecord(value, baseline!.UpdatedUtc);
            }

            if (workloads.Count == 0)
                workloads = null;
        }

        return RustNativeCore.SmartModelRecord(global, model, updated) with { Workloads = workloads };
    }
}
