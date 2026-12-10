using System;
using System.Buffers;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

public static partial class AiBackgroundPerformancePolicy
{

    internal static DateTime? AddSampleAndNextQuietEpochStartPhase(
        Queue<AiBackgroundLoadSample> samples, DateTime? previousStartUtc,
        bool comparable, double loadPercent, DateTime utcNow)
    {
        int count = samples.Count;
        if (count > MaxNativeSamples)
        {
            samples.Clear();
            return null;
        }
        using var buffer = QuietSampleBuffer.Create(count);
        var ticks = buffer.Ticks;
        var kinds = buffer.Kinds;
        var loads = buffer.Loads;
        int index = 0;
        foreach (AiBackgroundLoadSample sample in samples)
        {
            ticks[index] = sample.Utc.Ticks;
            kinds[index] = (byte)sample.Utc.Kind;
            loads[index++] = sample.LoadPercent;
        }
        if (RustNativeCore.TryAiQuietSampleAndNextEpoch(
                previousStartUtc, ticks, kinds, loads, count, comparable,
                utcNow.Ticks, (byte)utcNow.Kind, loadPercent, out int action, out DateTime? start))
        {
            ApplySampleDecision(samples, action, loadPercent, utcNow);
            return start;
        }
        if (!RustNativeCore.TryAiQuietAppendDecision(
                ticks, kinds, loads, count, comparable,
                utcNow.Ticks, (byte)utcNow.Kind, loadPercent, out action))
        {
            samples.Clear();
            return null;
        }
        ApplySampleDecision(samples, action, loadPercent, utcNow);
        return AiMaintenanceOpportunityPolicy.NextQuietEpochStart(
            previousStartUtc, samples, comparable, utcNow);
    }
}

