using System;
using System.Buffers;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

// Tiny hot-path sample: a value type avoids one managed heap object per
// accepted 20-300s quiet-window observation on the FanAgent tick.
public readonly record struct AiBackgroundLoadSample(DateTime Utc, double LoadPercent);

// NativeCore-only quiet-window policy. Queue mechanics stay managed; every
// decision comes from the native core and fails closed without it.
public static class AiBackgroundPerformancePolicy
{
    public const int RequiredSamples = 4;
    public const double MaximumQuietLoadPercent = 5.0;
    public static readonly TimeSpan MinimumObservationWindow = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan MaximumObservationWindow = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan MinimumSampleGap = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan MaximumSampleGap = TimeSpan.FromMinutes(5);

    private const int MaxNativeSamples = 4096;
    // The live queue is capped at four samples; reuse small interop buffers.
    private const int PooledSampleCapacity = 16;

    // Retain the conservative legacy call for other consumers.
    public static bool IsComparableQuietSample(bool gameActive, bool realIdle, double loadPercent) =>
        IsComparableQuietSample(gameActive, realIdle, loadPercent, AiWorkloadClass.Unknown);

    // Background above 3% is admitted ONLY after separate workload,
    // smoothness, stability, confidence, and live-mutation gates.
    public static bool IsComparableQuietSample(
        bool gameActive, bool realIdle, double loadPercent, AiWorkloadClass workload) =>
        RustNativeCore.TryAiQuietSampleAdmissible(
            gameActive, realIdle, loadPercent, (int)workload, out bool admissible) && admissible;

    public static bool HasStableMeasuredPressure(IReadOnlyCollection<AiBackgroundLoadSample> samples)
    {
        int count = samples.Count;
        if (count < RequiredSamples || count > MaxNativeSamples) return false;
        using var buffer = QuietSampleBuffer.Create(count);
        var ticks = buffer.Ticks;
        var kinds = buffer.Kinds;
        var loads = buffer.Loads;
        int index = 0;
        if (samples is Queue<AiBackgroundLoadSample> queue)
        {
            foreach (AiBackgroundLoadSample sample in queue)
            {
                ticks[index] = sample.Utc.Ticks;
                kinds[index] = (byte)sample.Utc.Kind;
                loads[index++] = sample.LoadPercent;
            }
        }
        else
        {
            foreach (AiBackgroundLoadSample sample in samples)
            {
                ticks[index] = sample.Utc.Ticks;
                kinds[index] = (byte)sample.Utc.Kind;
                loads[index++] = sample.LoadPercent;
            }
        }
        return RustNativeCore.TryAiQuietWindowStable(ticks, kinds, loads, count, out bool stable) && stable;
    }

    public static double MedianLoad(IReadOnlyCollection<AiBackgroundLoadSample> samples)
    {
        int count = samples.Count;
        if (count > MaxNativeSamples) return double.NaN;
        bool pooled = count <= PooledSampleCapacity;
        double[] loads = pooled
            ? ArrayPool<double>.Shared.Rent(PooledSampleCapacity)
            : new double[count];
        try
        {
            int index = 0;
            if (samples is Queue<AiBackgroundLoadSample> queue)
            {
                foreach (AiBackgroundLoadSample sample in queue)
                    loads[index++] = sample.LoadPercent;
            }
            else
            {
                foreach (AiBackgroundLoadSample sample in samples)
                    loads[index++] = sample.LoadPercent;
            }
            return RustNativeCore.TryAiQuietWindowMedian(loads, count, out double median)
                ? median
                : double.NaN;
        }
        finally
        {
            if (pooled)
                ArrayPool<double>.Shared.Return(loads);
        }
    }

    public static void AddSample(
        Queue<AiBackgroundLoadSample> samples,
        bool comparable,
        double loadPercent,
        DateTime utcNow)
    {
        int count = samples.Count;
        if (count > MaxNativeSamples)
        {
            samples.Clear();
            return;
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
        if (!RustNativeCore.TryAiQuietAppendDecision(
                ticks, kinds, loads, count, comparable,
                utcNow.Ticks, (byte)utcNow.Kind, loadPercent, out int action))
        {
            // Without the native decision core no quiet epoch is trusted.
            samples.Clear();
            return;
        }
        ApplySampleDecision(samples, action, loadPercent, utcNow);
    }

    internal static DateTime? AddSampleAndNextQuietEpochStart(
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

    private readonly ref struct QuietSampleBuffer
    {
        private readonly long[] _ticks;
        private readonly byte[] _kinds;
        private readonly double[] _loads;
        private readonly bool _pooled;

        private QuietSampleBuffer(long[] ticks, byte[] kinds, double[] loads, bool pooled)
        {
            _ticks = ticks;
            _kinds = kinds;
            _loads = loads;
            _pooled = pooled;
        }

        internal static QuietSampleBuffer Create(int count)
        {
            if (count <= PooledSampleCapacity)
            {
                return new QuietSampleBuffer(
                    ArrayPool<long>.Shared.Rent(PooledSampleCapacity),
                    ArrayPool<byte>.Shared.Rent(PooledSampleCapacity),
                    ArrayPool<double>.Shared.Rent(PooledSampleCapacity),
                    pooled: true);
            }

            return new QuietSampleBuffer(
                new long[count], new byte[count], new double[count], pooled: false);
        }

        internal long[] Ticks => _ticks;
        internal byte[] Kinds => _kinds;
        internal double[] Loads => _loads;

        public void Dispose()
        {
            if (!_pooled) return;
            ArrayPool<long>.Shared.Return(_ticks);
            ArrayPool<byte>.Shared.Return(_kinds);
            ArrayPool<double>.Shared.Return(_loads);
        }
    }

    private static void ApplySampleDecision(
        Queue<AiBackgroundLoadSample> samples, int action, double loadPercent, DateTime utcNow)
    {
        switch (action)
        {
            case 0:
                samples.Clear();
                return;
            case 1:
                return;
            case 3:
                // Corrupt queue or clock rollback: restart the epoch WITH the
                // new sample, exactly as the managed policy did.
                samples.Clear();
                break;
        }

        // Evict BEFORE appending so the 4-slot queue never grows to 5 entries.
        while (samples.Count >= RequiredSamples)
            samples.Dequeue();
        samples.Enqueue(new AiBackgroundLoadSample(utcNow, loadPercent));
    }
}