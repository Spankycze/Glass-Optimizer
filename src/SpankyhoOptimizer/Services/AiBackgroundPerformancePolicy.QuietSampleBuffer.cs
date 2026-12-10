using System;
using System.Buffers;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

public static partial class AiBackgroundPerformancePolicy
{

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
}

