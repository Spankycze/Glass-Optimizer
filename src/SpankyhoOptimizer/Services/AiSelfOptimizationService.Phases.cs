using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSelfOptimizationService
{

    private (bool Handled, long SampleTimestamp, double SinceLastSampleMs, bool ValidEpoch) SampleGatePhase(bool enabled, AiWorkloadClass workload)
    {
        if (!enabled)
        {
            if (_lastEnabledState != false)
            {
                ResetSamplingEpoch();
                WriteHealth(false, 0, "OFF");
            }
            _lastEnabledState = false;
            return (true, 0, 0, false);
        }

        // Disabled monitoring performs no high-resolution clock query.
        long sampleTimestamp = Stopwatch.GetTimestamp();
        // Compute the monotonic elapsed interval once, reusing it for both
        // epoch validation and the cached sampling interval admission.
        double sinceLastSampleMs = 0;
        bool validEpoch = _lastEnabledState == true &&
            AiSelfOptimizationPolicy.TryMonotonicElapsedMilliseconds(
                _lastSampleTimestamp, sampleTimestamp, Stopwatch.Frequency,
                out sinceLastSampleMs);
        if (!validEpoch)
            ResetSamplingEpoch();
        _lastEnabledState = true;
        // Cached ticks reuse the integer cadence policy, avoiding a TimeSpan
        // conversion while retaining the native sample schedule.
        int sampleIntervalMs = AiSelfOptimizationPolicy.SamplingIntervalMilliseconds(workload);
        // Clock corrections must not force a process snapshot or delay it.
        if (validEpoch && sinceLastSampleMs < sampleIntervalMs)
            return (true, sampleTimestamp, sinceLastSampleMs, validEpoch);
        return (false, sampleTimestamp, sinceLastSampleMs, validEpoch);
    }

    private int SampleMeasurePhase(AiWorkloadClass workload, long sampleTimestamp, double sinceLastSampleMs, bool validEpoch)
    {
        // The common cached tick needs no wall-clock read; only a real
        // native sample uses UTC for the persisted human-readable timestamp.
        DateTime now = DateTime.UtcNow;
        using Process process = Process.GetCurrentProcess();
        var (cpuHandled, cpuResult, cpu) = SampleMeasureCpuPhase(process, now, sampleTimestamp);
        if (cpuHandled) return cpuResult;
        var (percentHandled, percentResult, elapsedMs, cpuPercent) = SampleMeasurePercentPhase(process, cpu, now, sampleTimestamp, sinceLastSampleMs);
        if (percentHandled) return percentResult;
        return SampleMeasureCountersPhase(workload, process, cpu, now, sampleTimestamp, elapsedMs, cpuPercent);
    }
}

