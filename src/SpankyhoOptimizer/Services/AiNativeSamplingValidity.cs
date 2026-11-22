using System;

namespace SpankyhoOptimizer.Services;

// Reject native-counter discontinuities instead of reporting misleading CPU or
// physical-memory numbers after sleep/resume, clock changes or provider failure.
// NativeCore-only: without the native core no sample is trusted.
internal static class AiNativeSamplingValidity
{
    internal static bool CanCompareCpu(bool previousReadable, DateTime previousUtc,
        DateTime nowUtc, ulong oldTotal, ulong newTotal, ulong oldIdle, ulong newIdle) =>
        RustNativeCore.SampleCpuComparable(previousReadable, previousUtc.Ticks, nowUtc.Ticks,
            oldTotal, newTotal, oldIdle, newIdle);

    internal static bool TryUsedMemoryMb(ulong totalPhysicalBytes, ulong availablePhysicalBytes,
        out double usedMemoryMb) =>
        RustNativeCore.TrySampleUsedMemoryMb(totalPhysicalBytes, availablePhysicalBytes, out usedMemoryMb);
}
