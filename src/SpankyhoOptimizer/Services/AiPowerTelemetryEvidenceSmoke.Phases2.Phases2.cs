using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiPowerTelemetryEvidenceSmoke
{

    private static async Task MeasureCallerLatencyDeltasPhase(AiSystemPerformanceProbe probe)
    {
        // Measure caller-side latency and process-resource deltas using a
        // completed warm-up. This is observational, not an A/B performance claim.
        using (var current = System.Diagnostics.Process.GetCurrentProcess())
        {
            current.Refresh();
            long ramBefore = current.WorkingSet64;
            int handlesBefore = current.HandleCount;
            var cpuBefore = current.TotalProcessorTime;
            long callerMaxTicks = 0;
            long callerSumTicks = 0;
            long completionMaxTicks = 0;
            long completionSumTicks = 0;
            const int runs = 8;
            for (int i = 0; i < runs; i++)
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                Task<AiSystemPerformanceSample> pending = probe.SampleAsync(
                    System.Threading.CancellationToken.None);
                long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - begin;
                callerMaxTicks = Math.Max(callerMaxTicks, elapsed);
                callerSumTicks += elapsed;
                await pending;
                long completedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - begin;
                completionMaxTicks = Math.Max(completionMaxTicks, completedTicks);
                completionSumTicks += completedTicks;
            }
            current.Refresh();
            double tickMs = 1000d / System.Diagnostics.Stopwatch.Frequency;
            LogService.Info("power", $"AI_PROBE_CALLER_MEASURE n={runs} " +
                $"meanMs={callerSumTicks * tickMs / runs:0.000} " +
                $"maxMs={callerMaxTicks * tickMs:0.000} " +
                $"completeMeanMs={completionSumTicks * tickMs / runs:0.000} " +
                $"completeMaxMs={completionMaxTicks * tickMs:0.000} " +
                $"cpuDeltaMs={(current.TotalProcessorTime - cpuBefore).TotalMilliseconds:0.0} " +
                $"ramDeltaKb={(current.WorkingSet64 - ramBefore) / 1024} " +
                $"handleDelta={current.HandleCount - handlesBefore}");
        }
    }
}

